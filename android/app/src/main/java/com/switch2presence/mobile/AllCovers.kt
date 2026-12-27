package com.switch2presence.mobile

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import androidx.core.graphics.scale
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import kotlin.math.roundToInt

/** AGAIN: el servidor falló y puede que luego no. OFFLINE: ni siquiera contestó. */
enum class Got { SAVED, GONE, AGAIN, OFFLINE }

/** Consigue todos los elementos. Si se va la conexión espera y sigue donde iba, igual que en el PC. Devuelve cuántos guardó. */
suspend fun <T> getAll(items: List<T>, workers: Int, pause: Long, blocked: () -> Boolean, report: (done: Int, waiting: Boolean) -> Unit, online: () -> Boolean = { false }, get: suspend (T) -> Got): Int {
    val settled = BooleanArray(items.size); val tries = IntArray(items.size)
    val done = AtomicInteger(); val saved = AtomicInteger()
    var pending = items.indices.toList(); var wait = pause; var barren = 0
    while (pending.isNotEmpty()) {
        val before = saved.get(); val next = AtomicInteger(); val failed = AtomicInteger()
        if (!blocked()) coroutineScope {
            repeat(workers) {
                launch {
                    while (failed.get() < 12 && !blocked()) { // Doce fallos seguidos: no hay red y no tiene sentido probar con las demás.
                        ensureActive()
                        val i = pending.getOrNull(next.getAndIncrement()) ?: break
                        val r = get(items[i])
                        if (r == Got.SAVED) { saved.incrementAndGet(); failed.set(0) }
                        else if (r != Got.GONE && !(++tries[i] >= 5 && (r == Got.AGAIN || pending.size < 5))) { failed.incrementAndGet(); continue }
                        settled[i] = true
                        report(done.incrementAndGet(), false)
                    }
                }
            }
        }
        pending = pending.filter { !settled[it] }
        if (pending.isEmpty()) break
        if (saved.get() > before) { wait = pause; barren = 0 }
        // Con Internet y sin conseguir ninguna una y otra vez, el servidor de las que faltan está bloqueado o caído: se dejan para la próxima.
        else if (!online()) barren = 0 else if (++barren >= 8) break
        report(done.get(), true)
        delay(wait)
        wait = (wait * 2).coerceAtMost(pause * 6)
    }
    return saved.get()
}

/** Portadas de todo el catálogo, guardadas para siempre en el móvil y algo reducidas: ocupan un tercio y se ven igual a este tamaño. */
class AllCovers(private val context: Context, private val store: Store, private val scope: CoroutineScope, private val games: () -> List<Game>?, private val tell: (String) -> Unit) {
    data class State(val done: Int, val total: Int, val since: Long, val waiting: Boolean = false, val wifi: Boolean = false, val stopped: Long = 0)

    /** El rato parada no cuenta para calcular lo que queda. */
    private fun State.next(n: Int, wait: Boolean, noWifi: Boolean): State {
        val now = SystemClock.elapsedRealtime()
        return copy(done = maxOf(done, n), since = if (waiting && !wait) since + now - stopped else since, waiting = wait, wifi = noWifi, stopped = if (wait && !waiting) now else stopped)
    }

    val state = MutableStateFlow<State?>(null)
    private val folder = File(context.filesDir, "catalogo").apply { mkdirs() }
    private var job: Job? = null
    private val open = ConcurrentHashMap.newKeySet<HttpURLConnection>()
    /** Lista de juegos que ya se completó: al volver a la app no hace falta repasarla. */
    private var complete: List<Game>? = null
    @Volatile private var trouble = false
    private val network get() = context.getSystemService(ConnectivityManager::class.java)
    val metered get() = network.activeNetwork != null && network.isActiveNetworkMetered
    private val online get() = network.getNetworkCapabilities(network.activeNetwork)?.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED) == true

    private fun file(url: String) = File(folder, MessageDigest.getInstance("SHA-1").digest(url.toByteArray()).let { b -> String(CharArray(40) { HEX[b[it / 2].toInt() shr (if (it % 2 == 0) 4 else 0) and 15] }) } + ".webp")
    /** La guardada de ese juego, o null. */
    fun find(game: Game): File? = if (!store.anyCovers) null else listOfNotNull(game.cover, game.alt).map(::file).firstOrNull { it.exists() }
    /** Un apagón puede dejar un archivo vacío o a ceros: se borra para descargarla otra vez. */
    fun check(f: File) { if (f.parentFile == folder) scope.launch(Dispatchers.IO) { runCatching { if (ByteArray(4).also { head -> f.inputStream().use { it.read(head) } }.decodeToString() != "RIFF") { f.delete(); complete = null } } } }
    private fun List<Game>.unsaved(): List<Game> { val names = folder.list().orEmpty().toHashSet(); return filter { g -> listOfNotNull(g.cover, g.alt).let { u -> u.isNotEmpty() && u.none { file(it).name in names } } }.distinctBy { it.cover ?: it.alt } }
    suspend fun missing() = withContext(Dispatchers.IO) { games().orEmpty().unsaved().size }
    fun size() = folder.listFiles().orEmpty().sumOf { it.length() }
    fun free() = folder.usableSpace

    /** [paid]: el usuario aceptó usar datos móviles. Sin eso, espera a tener Wi-Fi. */
    fun start(asked: Boolean = false, paid: Boolean = false) {
        val all = games() ?: return
        if (job?.isActive == true) { state.value?.let { if (it.total - it.done > 60) serve() }; return } // Android pudo cerrar el servicio con la descarga a medias.
        // Sin Wi-Fi y sin pedirlo no hay nada que hacer todavía: se mira otra vez al volver a la app.
        if (!asked && (all === complete || metered || network.activeNetwork == null)) return
        val old = job
        trouble = false
        job = scope.launch {
            try {
                old?.join() // Una recién detenida puede tardar en soltar sus conexiones.
                val list = withContext(Dispatchers.IO) { folder.listFiles { f -> f.name.endsWith(".tmp") }?.forEach { it.delete() }; all.unsaved() }
                if (list.isEmpty()) { complete = all; if (asked) tell(tr("Ya tienes todas las portadas guardadas.")); return@launch }
                if (withContext(Dispatchers.IO) { free() } < RESERVE) { if (asked) throw NoRoom(); return@launch }
                store.anyCovers = true
                state.value = State(0, list.size, SystemClock.elapsedRealtime())
                // Con la pantalla apagada, Android pararía la descarga sin un servicio a la vista.
                if (list.size > 60) serve()
                val blocked = { !paid && metered }
                val saved = withContext(Dispatchers.IO) {
                    getAll(list, 6, 5000, blocked, { done, waiting -> state.update { it?.next(done, waiting, waiting && blocked()) } }, { !blocked() && online }) { get(it) }
                }
                if (!trouble) complete = all
                if (asked && saved == 0) tell(if (trouble) tr("No se pudo descargar ninguna portada. Prueba más tarde.") else tr("Ya tienes todas las portadas guardadas.")) else if (asked || saved > 60) tell(tr("{0} portadas guardadas. Ya se ven sin Internet.", count(saved)))
            } catch (e: NoRoom) { tell(tr("Queda poco espacio en el móvil. Lo descargado se conserva.")) }
            catch (e: CancellationException) { throw e }
            catch (e: Exception) { if (asked) tell(tr("No se pudo completar.")) }
            finally { state.value = null }
        }
    }

    private fun serve() { runCatching { ContextCompat.startForegroundService(context, Intent(context, CoverService::class.java)) } }

    private class NoRoom : Exception()

    private fun get(g: Game): Got {
        if (free() < RESERVE) throw NoRoom()
        var result = Got.GONE
        for (url in listOfNotNull(g.cover, g.alt)) {
            val r = download(url)
            if (r == Got.SAVED) return r
            if (r != Got.GONE) { result = r; trouble = true }
        }
        return result
    }

    private fun download(url: String): Got {
        val c = try { URL(url).openConnection() as HttpURLConnection } catch (e: Exception) { return Got.GONE }
        val temp = File(folder, UUID.randomUUID().toString() + ".tmp")
        open += c
        try {
            c.connectTimeout = 15_000; c.readTimeout = 20_000
            val code = c.responseCode
            if (code != 200) return if (code in 400..499 && code != 408 && code != 429) Got.GONE else Got.AGAIN
            val bytes = c.inputStream.use { it.readBytes() }
            if (c.contentLength > 0 && bytes.size < c.contentLength) return Got.OFFLINE
            val image = BitmapFactory.decodeByteArray(bytes, 0, bytes.size) ?: return Got.GONE
            val part = SIDE.toFloat() / maxOf(image.width, image.height)
            val small = if (part >= 1) image else image.scale((image.width * part).roundToInt().coerceAtLeast(1), (image.height * part).roundToInt().coerceAtLeast(1))
            @Suppress("DEPRECATION")
            val written = temp.outputStream().use { small.compress(if (Build.VERSION.SDK_INT >= 30) Bitmap.CompressFormat.WEBP_LOSSY else Bitmap.CompressFormat.WEBP, 80, it) }
            return if (written && temp.renameTo(file(url))) Got.SAVED else Got.AGAIN
        } catch (e: IOException) { return Got.OFFLINE }
        catch (e: RuntimeException) { return Got.AGAIN }
        catch (e: OutOfMemoryError) { return Got.AGAIN }
        finally { open -= c; temp.delete(); c.disconnect() }
    }

    /** Deja de guardar el catálogo entero. Lo descargado se queda. */
    fun stop() {
        store.allCovers = false
        job?.cancel()
        state.value = null
        scope.launch(Dispatchers.IO) { open.forEach { runCatching { it.disconnect() } } }
    }

    suspend fun clear() {
        stop(); job?.join()
        withContext(Dispatchers.IO) { folder.listFiles()?.forEach { it.delete() } }
        store.anyCovers = false
        complete = null
    }

    companion object {
        private const val SIDE = 384
        private const val HEX = "0123456789abcdef"
        const val RESERVE = 300L shl 20
        /** De media: lo que se descarga y lo que ocupa cada una ya reducida, en KB. */
        const val DOWN = 79
        const val KEPT = 27
    }
}

fun coverNote(s: AllCovers.State): String = if (s.wifi) tr("Guardadas {0} de {1}. Esperando a tener Wi-Fi para no gastar datos.", count(s.done), count(s.total))
    else if (s.waiting) tr("Guardadas {0} de {1}. Sin conexión: seguirá sola en cuanto vuelva.", count(s.done), count(s.total))
    else tr("Guardando portadas: {0} de {1}.", count(s.done), count(s.total)) + (SystemClock.elapsedRealtime() - s.since).let { ms ->
        if (s.done < 50 || ms < 5000) "" else " " + tr("Quedan unos {0} min.", (ms / 60_000.0 / s.done * (s.total - s.done)).roundToInt().coerceAtLeast(1)) }

/** Mantiene la descarga de portadas en marcha con la app en segundo plano, y enseña cómo va. */
class CoverService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val lock by lazy { getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "LinkPulse:portadas").apply { setReferenceCounted(false) } }
    private var watch: Job? = null
    private var last = 0

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        last = startId
        if (intent?.action == STOP) hub.covers.stop()
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, tr("Descarga de portadas"), NotificationManager.IMPORTANCE_LOW))
        try { ServiceCompat.startForeground(this, 3, notification(hub.covers.state.value), if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0) }
        catch (e: IllegalStateException) { stopSelf(); return START_NOT_STICKY }
        if (watch?.isActive != true) watch = scope.launch {
            var shown: AllCovers.State? = null; var awake = 0L
            while (true) {
                val s = hub.covers.state.value ?: break
                val now = SystemClock.elapsedRealtime(); val idle = if (s.waiting) now - s.stopped else 0
                // Esperando la red no se gasta batería: pasados unos minutos el móvil puede dormir, y a la media hora se deja para cuando se abra la app.
                if (idle > 30 * 60_000) break
                if (idle > 5 * 60_000) { if (lock.isHeld) lock.release() } else if (!lock.isHeld || now - awake > 60_000) { lock.acquire(10 * 60_000L); awake = now }
                if (s != shown) { shown = s; manager.notify(3, notification(s)) }
                delay(1000)
            }
            stopForeground(STOP_FOREGROUND_REMOVE)
            if (lock.isHeld) lock.release()
            stopSelf(last) // Si entre tanto se pidió otra descarga, sigue en marcha.
        }
        return START_NOT_STICKY
    }

    /** Android 15 limita las horas de descarga en segundo plano; al abrir la app sigue donde iba. */
    override fun onTimeout(startId: Int, fgsType: Int) { stopForeground(STOP_FOREGROUND_REMOVE); stopSelf() }

    override fun onDestroy() { scope.cancel(); if (lock.isHeld) lock.release(); super.onDestroy() }

    private fun notification(s: AllCovers.State?): Notification = NotificationCompat.Builder(this, CHANNEL).setSmallIcon(R.drawable.ic_mark).setColor(0xFFE60012.toInt()).setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
        .setContentTitle(tr("Descarga de portadas")).setContentText(s?.let(::coverNote)).setProgress(s?.total ?: 0, s?.done ?: 0, s == null || s.waiting)
        .setContentIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE))
        .addAction(0, tr("Detener"), PendingIntent.getService(this, 2, Intent(this, CoverService::class.java).setAction(STOP), PendingIntent.FLAG_IMMUTABLE)).build()

    private companion object { const val CHANNEL = "portadas"; const val STOP = "detener" }
}
