package com.switch2presence.mobile

import android.net.Uri
import android.os.Build
import android.util.Base64
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedReader
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.time.LocalDate
import java.time.ZoneId
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

enum class PcConnection { UNPAIRED, SEARCHING, CONNECTED, REJECTED }

/** Contenido del código QR. */
data class PairingLink(val hosts: List<String>, val port: Int, val fingerprint: String, val code: String, val name: String) {
    companion object {
        fun parse(text: String): PairingLink? = runCatching {
            val u = Uri.parse(text)
            require(u.scheme == "s2dp" && u.getQueryParameter("v") == "1")
            // Solo direcciones de la red local: un enlace malicioso no puede llevar el móvil a Internet.
            val hosts = u.getQueryParameter("h")!!.split(',').filter(::isPrivateAddress)
            PairingLink(hosts.also { require(it.isNotEmpty()) }, u.getQueryParameter("p")!!.toInt().also { require(it in 1..65535) },
                u.getQueryParameter("f")!!.also { require(it.length == 43) }, u.getQueryParameter("c")!!, u.getQueryParameter("n")!!.take(40))
        }.getOrNull()
    }
}

/** Conexión con la aplicación del PC. Solo se mantiene con la app a la vista, para no gastar batería. */
class PcLink(private val store: Store, private val scope: CoroutineScope) {
    val connection = MutableStateFlow(if (store.pcName == null) PcConnection.UNPAIRED else PcConnection.SEARCHING)
    val pcName = MutableStateFlow(store.pcName)
    val playing = MutableStateFlow<Playing?>(null)
    /** Estado de Discord en el PC, para explicar por qué algo no se ve. */
    val discord = MutableStateFlow("")
    val cardMode = MutableStateFlow(false)
    /** Cambia cuando cambian los favoritos del PC; -1 con un PC anterior a la 1.5, que no los sincroniza. */
    val favoritesRevision = MutableStateFlow(-1)
    /** Versión de lo personalizado en el PC; -1 si no lo admite (anterior a la 1.14). */
    val ownRevision = MutableStateFlow(-1)
    /** Último cambio del historial del PC; -1 con un PC anterior a la 1.12, que no lo sincroniza, y -2 si aún no se sabe. */
    val historyRevision = MutableStateFlow(-2L)
    var onConnected: suspend () -> Unit = {}

    private class Line(val socket: SSLSocket, val reader: BufferedReader) {
        val write = Mutex()
        val pending = ConcurrentHashMap<Int, CompletableDeferred<JSONObject>>()
        suspend fun send(o: JSONObject) = write.withLock { withContext(Dispatchers.IO) { socket.outputStream.run { write((o.toString() + "\n").toByteArray()); flush() } } }
        fun close() { runCatching { socket.close() }; pending.values.forEach { it.completeExceptionally(IOException(tr("Conexión cerrada"))) } }
    }

    @Volatile private var line: Line? = null
    private var loop: Job? = null
    private val counter = AtomicInteger()

    /** La app está a la vista. Vincular puede terminar cuando ya no lo está. */
    @Volatile private var visible = false
    fun show() { visible = true; start() }
    fun hide() { visible = false; stop() }

    private fun start() {
        if (loop?.isActive == true || store.pcName == null) return
        loop = scope.launch(Dispatchers.IO) {
            var wait = 1000L
            while (isActive) {
                val pc = store.pc ?: run { connection.value = PcConnection.UNPAIRED; null } ?: break
                if (connection.value != PcConnection.REJECTED) connection.value = PcConnection.SEARCHING
                val socket = open(pc)
                if (socket != null) {
                    val stayed = runCatching { serve(pc, socket) }.getOrDefault(false)
                    if (connection.value == PcConnection.REJECTED) break
                    if (stayed) wait = 1000
                }
                if (isActive) connection.value = PcConnection.SEARCHING
                playing.value = null
                delay(wait)
                wait = (wait * 2).coerceAtMost(15000)
            }
        }
    }

    private fun stop() {
        loop?.cancel()
        loop = null
        line?.close()
        line = null
        playing.value = null
        if (connection.value == PcConnection.CONNECTED) connection.value = PcConnection.SEARCHING
    }

    fun unpair() {
        stop()
        store.pc = null
        pcName.value = null
        connection.value = PcConnection.UNPAIRED
    }

    /** Vincula con el código de un solo uso y guarda el token que devuelve el PC. */
    suspend fun pair(link: PairingLink): Result<String> = withContext(Dispatchers.IO) {
        runCatching {
            val (socket, host) = link.hosts.firstNotNullOfOrNull { h -> connect(h, link.port, link.fingerprint)?.let { it to h } }
                ?: throw IOException(tr("No se encuentra el PC. Comprueba que ambos usan la misma red Wi-Fi y pulsa «Permitir en el cortafuegos» en el PC."))
            val line = Line(socket, socket.inputStream.bufferedReader())
            try {
                line.send(JSONObject().put("op", "pair").put("code", link.code).put("name", deviceName(Build.MANUFACTURER, Build.MODEL)))
                val answer = JSONObject(line.reader.readLine() ?: throw IOException(tr("El PC cerró la conexión.")))
                if (!answer.optBoolean("ok")) throw IOException(tr("El código ya se ha usado o ha caducado. Abre otro en el PC."))
                stop()
                if (store.pc?.fingerprint != link.fingerprint) store.forgetSync()
                store.pc = PairedPc(answer.getString("pc"), listOf(host) + (link.hosts - host), link.port, link.fingerprint, answer.getString("token"))
                pcName.value = answer.getString("pc")
                connection.value = PcConnection.SEARCHING
            } finally { line.close() }
            if (visible) start()
            pcName.value!!
        }
    }

    /** Envía una orden y espera la respuesta del PC. */
    suspend fun ask(op: String, extra: JSONObject.() -> Unit = {}): JSONObject {
        val l = line ?: throw IOException(tr("El PC no está conectado."))
        val n = counter.incrementAndGet()
        val answer = CompletableDeferred<JSONObject>()
        l.pending[n] = answer
        try {
            l.send(JSONObject().put("op", op).put("n", n).apply(extra))
            val o = withTimeout(8000) { answer.await() }
            o.text("error")?.let { throw IOException(tr(it)) } // El PC los manda siempre en español.
            o.optJSONObject("state")?.let(::apply)
            return o
        } finally { l.pending.remove(n) }
    }

    suspend fun send(sessions: List<Session>) {
        ask("sessions") {
            put("items", JSONArray(sessions.map(::toJson)))
        }
    }

    /** Envía los favoritos y recibe el resultado de unirlos. Se manda la antigüedad, no la hora: los relojes pueden diferir. */
    suspend fun favorites(mine: Map<String, Mark>): Pair<Map<String, Mark>, Int> {
        val sent = System.currentTimeMillis()
        val o = ask("favorites") { put("items", JSONArray(mine.map { (id, m) -> JSONObject().put("id", id).put("fav", m.favorite).put("ago", sent - m.at) })) }
        val now = System.currentTimeMillis()
        val a = o.getJSONArray("favorites")
        return List(a.length()) { a.getJSONObject(it) }.associate { it.getString("id") to Mark(it.getBoolean("fav"), now - it.getLong("ago")) } to o.getInt("favRev")
    }

    /** Envía lo personalizado y recibe el resultado de unirlo. Por partes: un envío muy grande lo rechaza el PC. */
    suspend fun personal(mine: Collection<PersonalItem>): Pair<List<PersonalItem>, Int> {
        val parts = ArrayList<ArrayList<PersonalItem>>().apply { add(ArrayList()) }
        var size = 0
        for (i in mine) { if (size > 100_000) { parts += ArrayList<PersonalItem>(); size = 0 }; parts.last() += i; size += i.data.length + i.id.length + 60 }
        lateinit var o: JSONObject
        parts.forEachIndexed { n, part ->
            o = ask("personal") {
                val now = System.currentTimeMillis()
                put("items", JSONArray(part.map { JSONObject().put("k", it.kind).put("i", it.id).put("d", it.data).put("ago", (now - it.at).coerceAtLeast(0)) }))
                put("last", n == parts.lastIndex)
            }
        }
        val now = System.currentTimeMillis()
        val a = o.getJSONArray("personal")
        return List(a.length()) { a.getJSONObject(it) }.map { PersonalItem(it.getString("k"), it.getString("i"), it.getString("d"), now - it.getLong("ago")) }.filter(Personal::valid) to o.getInt("ownRev")
    }

    /** Historial y fichas en los dos sentidos. */
    suspend fun sync(out: Outgoing): Incoming {
        val o = ask("sync") {
            store.syncStore?.let { put("store", it); put("since", store.syncRevision) }
            put("deleted", JSONArray(out.deleted.map { JSONObject().put("uid", it) }))
            put("sessions", JSONArray(out.sessions.map(::toJson)))
            val now = System.currentTimeMillis()
            put("cards", JSONArray(out.cards.map { it.toJson(now) }))
        }
        val now = System.currentTimeMillis()
        fun <T> list(name: String, read: (JSONObject) -> T) = o.getJSONArray(name).let { a -> List(a.length()) { read(a.getJSONObject(it)) } }
        return Incoming(o.getString("store"), o.getLong("rev"), o.getBoolean("more"), o.getJSONArray("deleted").let { a -> List(a.length(), a::getString) },
            list("sessions") { s -> Session(s.getString("uid"), Game.fromJson(s), s.getLong("start"), s.getLong("end"), s.getLong("seconds")) }, list("cards") { Card.fromJson(it, now) })
    }

    private fun toJson(s: Session) = s.game.toJson().put("uid", s.uid).put("start", s.start).put("end", s.end).put("seconds", s.seconds)

    /** Un PC anterior a la 1.8 solo manda las últimas partidas: el resumen se calcula con ellas. */
    suspend fun history(): HistoryData {
        val r = ask("history")
        val a = r.getJSONArray("history")
        val list = List(a.length()) { i -> a.getJSONObject(i).let { o -> Session(o.text("uid").orEmpty(), Game.fromJson(o), o.getLong("start"), o.getLong("start"), o.getLong("seconds"), if (o.has("sid")) o.getLong("sid") else null) } }
        val days = r.optJSONArray("days") ?: return summarize(list, LocalDate.now(), ZoneId.systemDefault(), true)
        val top = r.getJSONArray("top")
        return HistoryData(list, List(7) { days.getLong(it) }, List(top.length()) { i -> top.getJSONObject(i).let { o -> GameTotal(Game.fromJson(o), o.getInt("sessions"), o.getLong("seconds")) } }, r.getLong("total"), r.getInt("sessions"), r.getInt("games"), true)
    }

    suspend fun detail(d: Detail) { ask("detail") { d.write(this) } }
    suspend fun forget(id: Long) { ask("forget") { put("sid", id) } }

    private suspend fun serve(pc: PairedPc, socket: SSLSocket): Boolean {
        val l = Line(socket, socket.inputStream.bufferedReader())
        try {
            l.send(JSONObject().put("op", "auth").put("token", pc.token))
            val hello = JSONObject(runInterruptible { l.reader.readLine() } ?: return false)
            if (!hello.optBoolean("ok")) { connection.value = PcConnection.REJECTED; return false }
            socket.soTimeout = 50000
            line = l
            historyRevision.value = -2
            connection.value = PcConnection.CONNECTED
            val pings = scope.launch(Dispatchers.IO) { while (isActive) { delay(20000); runCatching { l.send(JSONObject().put("op", "ping")) }.onFailure { l.close() } } }
            scope.launch { runCatching { onConnected() } }
            try {
                while (true) {
                    val o = JSONObject(l.reader.readLine() ?: break)
                    val waiting = if (o.has("n")) l.pending[o.getInt("n")] else null
                    if (waiting != null) waiting.complete(o) else o.optJSONObject("state")?.let(::apply)
                }
            } finally { pings.cancel() }
            return true
        } finally {
            if (line === l) line = null
            l.close()
        }
    }

    /**
     * Detiene lo que publique el PC aunque la app no esté abierta: el botón de ajustes rápidos y la notificación también pueden empezar una partida.
     * Si el PC no está en esta red, no hay nada que detener y se deja estar.
     */
    suspend fun release() = withContext(Dispatchers.IO) {
        if (line != null) { if (playing.value?.status == Status.PLAYING) runCatching { ask("stop") }; return@withContext }
        val pc = store.pc ?: return@withContext
        val l = open(pc)?.let { Line(it, it.inputStream.bufferedReader()) } ?: return@withContext
        try {
            l.send(JSONObject().put("op", "auth").put("token", pc.token))
            if (!JSONObject(l.reader.readLine() ?: return@withContext).optBoolean("ok")) return@withContext
            l.send(JSONObject().put("op", "state").put("n", 1))
            var o: JSONObject
            do o = JSONObject(l.reader.readLine() ?: return@withContext) while (o.optInt("n") != 1)
            if (!o.optJSONObject("state")?.optString("status").equals("playing", ignoreCase = true)) return@withContext
            l.send(JSONObject().put("op", "stop").put("n", 2))
            do o = JSONObject(l.reader.readLine() ?: return@withContext) while (o.optInt("n") != 2)
        } catch (e: IOException) { // El PC se apagó o cambió de red a mitad.
        } catch (e: org.json.JSONException) {
        } finally { l.close() }
    }

    private fun apply(s: JSONObject) {
        val status = Status.valueOf(s.getString("status").uppercase())
        val elapsed = s.getLong("elapsedMs")
        discord.value = s.getString("discord")
        cardMode.value = s.getString("mode") == "WithCard"
        favoritesRevision.value = s.optInt("favRev", -1)
        ownRevision.value = s.optInt("ownRev", -1)
        historyRevision.value = s.optJSONObject("history")?.getLong("rev") ?: -1
        playing.value = s.optJSONObject("game")?.let { g ->
            Playing(Source.PC, status, Game.fromJson(g), System.currentTimeMillis() - elapsed, elapsed, s.optBoolean("handheld"), s.optBoolean("published"), Detail.read(s), s.optJSONArray("lines")?.let { l -> l.optString(0) to l.optString(1) })
        }
    }

    private class Found(val socket: SSLSocket, val host: String, val port: Int)

    /**
     * Prueba a la vez todas las direcciones conocidas y, por si el router cambió la del PC, pregunta a la red. Gana la primera en responder.
     * Cada intento sale un poco después que el anterior, para no abrir de más cuando la dirección habitual funciona.
     */
    private suspend fun open(pc: PairedPc): SSLSocket? {
        val answers = Channel<Found?>(Channel.UNLIMITED) { it?.socket?.close() }
        val attempts = pc.hosts.map { host -> { connect(host, pc.port, pc.fingerprint)?.let { Found(it, host, pc.port) } } } +
            { discover(pc)?.let { (host, port) -> connect(host, port, pc.fingerprint)?.let { Found(it, host, port) } } }
        // Fuera de este ámbito a propósito: conectar no se puede interrumpir y no hay que esperar a los que pierden.
        val jobs = attempts.mapIndexed { i, attempt ->
            scope.launch(Dispatchers.IO) {
                delay(i * 250L)
                val found = attempt()
                if (answers.trySend(found).isFailure) found?.socket?.close()
            }
        }
        try {
            repeat(attempts.size) {
                val found = answers.receive() ?: return@repeat
                if (found.host != pc.hosts.first() || found.port != pc.port) store.pc = pc.copy(hosts = (listOf(found.host) + pc.hosts).distinct().take(5), port = found.port)
                return found.socket
            }
            return null
        } finally {
            jobs.forEach { it.cancel() }
            answers.cancel()
        }
    }

    private fun discover(pc: PairedPc): Pair<String, Int>? = runCatching {
        val id = pc.fingerprint.take(16)
        DatagramSocket().use { s ->
            s.broadcast = true
            s.soTimeout = 1500
            val ask = "S2DP?$id".toByteArray()
            s.send(DatagramPacket(ask, ask.size, InetAddress.getByName("255.255.255.255"), pc.port))
            val p = DatagramPacket(ByteArray(100), 100)
            s.receive(p)
            val answer = String(p.data, 0, p.length)
            require(answer.startsWith("S2DP!$id:"))
            p.address.hostAddress!! to answer.substringAfter("$id:").toInt().also { require(it in 1..65535) } // Cualquiera en la red puede responder.
        }
    }.getOrNull()

    /** Acepta únicamente el certificado cuya huella venía en el código QR. */
    private fun connect(host: String, port: Int, fingerprint: String): SSLSocket? {
        val raw = Socket()
        return try {
            raw.connect(InetSocketAddress(host, port), 2500)
            raw.soTimeout = 8000
            raw.tcpNoDelay = true
            val pinned = object : X509TrustManager {
                override fun checkClientTrusted(chain: Array<X509Certificate>, type: String) = throw CertificateException()
                override fun checkServerTrusted(chain: Array<X509Certificate>, type: String) {
                    val hash = Base64.encodeToString(MessageDigest.getInstance("SHA-256").digest(chain[0].encoded), Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING)
                    if (!MessageDigest.isEqual(hash.toByteArray(), fingerprint.toByteArray())) throw CertificateException(tr("El PC no es el vinculado"))
                }
                override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
            }
            val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(pinned), null) }
            (tls.socketFactory.createSocket(raw, host, port, true) as SSLSocket).apply { startHandshake() }
        } catch (e: IOException) {
            runCatching { raw.close() }
            null
        }
    }
}
