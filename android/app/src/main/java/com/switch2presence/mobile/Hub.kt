package com.switch2presence.mobile

import android.app.Application
import android.database.sqlite.SQLiteException
import android.util.Log
import android.content.Context
import android.content.Intent
import androidx.core.content.ContextCompat
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.disk.DiskCache
import coil3.executeBlocking
import coil3.request.CachePolicy
import coil3.request.ErrorResult
import coil3.request.ImageRequest
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okio.Path.Companion.toOkioPath
import org.json.JSONObject
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.temporal.ChronoUnit
import java.util.UUID

class App : Application(), SingletonImageLoader.Factory {
    val hub by lazy { Hub(this) }

    /** Las portadas vistas se quedan guardadas con los datos de la app, no en la caché que Android vacía cuando quiere. Al llegar al límite se va la que lleva más tiempo sin verse. */
    override fun newImageLoader(context: PlatformContext) = ImageLoader.Builder(context)
        .diskCache { DiskCache.Builder().directory(filesDir.resolve("portadas").toOkioPath()).maxSizeBytes(400L shl 20).build() }.build()

    override fun onCreate() { super.onCreate(); Lang.load(this) }
}

val Context.hub get() = (applicationContext as App).hub

data class Pairing(val link: PairingLink, val working: Boolean = false, val error: String? = null)

/** Decide quién publica (el PC o este móvil) y se asegura de que nunca lo hagan los dos a la vez. */
class Hub(private val context: Context) {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val store = Store(context)
    val pc = PcLink(store, scope)
    val account = DiscordAccount(store, scope)
    val games = MutableStateFlow<List<Game>?>(null)
    val covers = AllCovers(context, store, scope, { games.value }) { message.value = it }
    private var loading = false
    private var marks = store.marks
    val favorites = MutableStateFlow(favoriteIds())
    /** Versión de los favoritos del PC que ya tiene este móvil. */
    private var syncedRevision = -1
    val look = MutableStateFlow(store.look)
    /** Lo que se cuenta en Ajustes sobre la última búsqueda de juegos nuevos. */
    val catalogNote = MutableStateFlow<String?>(null)
    private var checking = false
    val recent = MutableStateFlow(store.recent)
    val target = MutableStateFlow(store.target)
    val busy = MutableStateFlow(false)
    val message = MutableStateFlow<String?>(null)
    /** Partida que publica este móvil. */
    val local = MutableStateFlow<Playing?>(null)
    /** Lo que se enseña en pantalla: la partida del móvil o, si no hay, la del PC. */
    val shown = combine(local, pc.playing) { phone, remote -> phone ?: remote }.stateIn(scope, SharingStarted.Eagerly, null)
    /** Vinculación pendiente de confirmar. Vive aquí para que girar el móvil no la cierre. */
    val pairing = MutableStateFlow<Pairing?>(null)
    private var uid = ""
    private var began = 0L
    /** Cuándo se empezó o se reanudó por última vez aquí y en el PC. El cronómetro no sirve para compararlos: incluye lo jugado antes de una pausa. */
    private var started = 0L
    private var pcStarted = 0L
    private var pcBefore: Playing? = null
    /** Tiempo jugado cuando el usuario tocó la partida por última vez. */
    private var touched = 0L
    /** Lo que la partida ya llevaba en el PC. Se ve en el cronómetro, pero el historial lo cuenta en la sesión del PC. */
    private var carried = 0L
    /** Partidas de este móvil y las copiadas del PC. Con un PC anterior a la 1.12, las suyas mientras esté conectado. */
    val record = MutableStateFlow<HistoryData?>(null)
    val cards = MutableStateFlow<Map<String, Card>>(emptyMap())
    private val syncing = Mutex()
    val newVersion = MutableStateFlow(store.latest?.takeIf { isNewer(it, BuildConfig.VERSION_NAME) })
    val dismissed = MutableStateFlow(store.dismissed)
    val tellUpdates = MutableStateFlow(store.checkUpdates)
    val updateNote = MutableStateFlow<String?>(null)
    val limit = MutableStateFlow(store.limit)

    /** Lo pide la pantalla. El servicio en segundo plano no necesita los 20.000 juegos en memoria. */
    fun loadGames() {
        if (loading) return
        loading = true
        scope.launch { games.value = withContext(Dispatchers.Default) { store.loadGames() }; checkCatalog(); resumeCovers(); keepCovers() }
    }

    /** Busca juegos nuevos o cambiados dos veces al día como mucho; son unas decenas de fichas. Sin Internet no molesta: ya se probará luego. */
    fun checkCatalog(force: Boolean = false, all: Boolean = false, paid: Boolean = false) {
        val now = System.currentTimeMillis()
        if (checking || games.value == null || (!force && now - store.catalogChecked in 0..12 * 3_600_000L)) return
        checking = true
        catalogNote.value = tr("Buscando juegos nuevos…")
        scope.launch {
            val before = games.value.orEmpty()
            runCatching {
                val since = if (store.catalogChecked > 0) Instant.ofEpochMilli(store.catalogChecked) else Instant.parse(BuildConfig.CATALOG_DATE + "T00:00:00Z")
                val received = withContext(Dispatchers.IO) { store.updates.download(since.minus(2, ChronoUnit.DAYS)) }
                store.catalogChecked = now
                if (received > 0) games.value = withContext(Dispatchers.Default) { merge(games.value.orEmpty(), store.updates.games()) }
            }.onSuccess {
                val added = games.value.orEmpty().size - before.size
                catalogNote.value = if (added == 1) tr("Se ha añadido 1 juego nuevo.") else if (added > 1) tr("Se han añadido {0} juegos nuevos.", added) else tr("Tu lista está al día.")
            }.onFailure { catalogNote.value = if (force) tr("No se pudo consultar la web de Nintendo. Comprueba tu conexión.") else null }
            checking = false
            if (all) covers.start(asked = true, paid = paid) else resumeCovers()
        }
    }

    /** Juegos nuevos y todas las portadas que falten. Si se corta, sigue la próxima vez que se abra la app. */
    fun updateAll() { val paid = covers.metered; store.allCovers = true; if (checking) covers.start(asked = true, paid = paid) else checkCatalog(force = true, all = true, paid = paid) }

    fun resumeCovers() { if (store.allCovers) covers.start() }

    private val reading = Mutex()
    private var recordDay: Pair<LocalDate, ZoneId>? = null
    /** Terminó una partida, quizá desde la notificación o el botón rápido, y el historial leído aún no la tiene. */
    private var behind = false
    private fun today() = LocalDate.now() to ZoneId.systemDefault()

    /** La semana y la racha dependen del día: con la app en memoria desde ayer hay que contarlas otra vez. */
    fun refreshDay() { if (record.value != null && (behind || recordDay != today())) scope.launch { loadRecord() } }

    /** Las partidas de aquí se ven ya; las del PC, al llegar. De una en una: una lectura vieja no debe pisar a otra más nueva. */
    suspend fun loadRecord() = reading.withLock {
        recordDay = today()
        behind = false
        val old = pc.connection.value == PcConnection.CONNECTED && pc.historyRevision.value == -1L
        if (record.value == null || !old) record.value = withContext(Dispatchers.IO) { summarize(store.sessions(limit = 20_000), LocalDate.now(), ZoneId.systemDefault()) }
        if (old) runCatching { pc.history() }.onSuccess { record.value = it }
    }

    fun forget(s: Session) = act(wait = true) {
        s.pcId?.let { pc.forget(it) }
        if (s.uid.isNotEmpty()) withContext(Dispatchers.IO) { store.deleteSession(s.uid) }
        loadRecord()
        scope.launch { syncHistory() }
    }

    fun forgetAll() = act(wait = true) {
        withContext(Dispatchers.IO) { store.deleteSessions() }
        loadRecord()
        message.value = tr("Historial borrado")
        scope.launch { syncHistory() }
    }

    suspend fun daysOf(game: String) = withContext(Dispatchers.IO) { playDays(store.sessionsOf(game), ZoneId.systemDefault()) }

    /** Fichas recién cambiadas que aún se están escribiendo: al releer no deben volver atrás. */
    private val unsaved = HashMap<String, Card>()
    private val writing = Mutex()
    private suspend fun loadCards() = writing.withLock { cards.value = (withContext(Dispatchers.IO) { store.cards() }.associateBy { it.game.id } + unsaved).filterValues { !it.empty } }

    /** Guarda la ficha con la hora de ahora. Vacía también se guarda, para vaciarla en el PC. */
    fun saveCard(card: Card) {
        val known = cards.value[card.game.id]
        if (if (known == null) card.empty else card.same(known)) return
        val now = System.currentTimeMillis()
        val new = card.copy(at = maxOf(now, known?.at?.takeIf { it <= now }?.plus(1) ?: 0))
        unsaved[card.game.id] = new
        cards.value = if (new.empty) cards.value - card.game.id else cards.value + (card.game.id to new)
        scope.launch {
            writing.withLock { withContext(Dispatchers.IO) { keep { store.saveCard(new) } }; if (unsaved[card.game.id] === new) unsaved.remove(card.game.id) }
            syncHistory()
        }
    }

    /** Descarga las portadas de los juegos del usuario que aún no estén guardadas, de una en una, para verlas sin conexión. */
    private suspend fun keepCovers() = withContext(Dispatchers.IO) {
        val loader = SingletonImageLoader.get(context); val disk = runCatching { loader.diskCache }.getOrNull() ?: return@withContext
        val ids = (recent.value + favorites.value + cards.value.keys).toSet()
        val mine = pick(games.value.orEmpty(), ids.toList()) + store.sessions(limit = 2000).map { it.game }
        var failed = 0
        for (g in mine.distinctBy { it.id }) {
            val urls = listOfNotNull(g.cover, g.alt)
            if (urls.isEmpty() || covers.find(g) != null || urls.any { u -> runCatching { disk.openSnapshot(u)?.use { true } }.getOrNull() == true }) continue
            val answers = urls.asSequence().map { u -> loader.executeBlocking(ImageRequest.Builder(context).data(u).size(32).memoryCachePolicy(CachePolicy.DISABLED).build()) }
            // Una portada que ya no existe no dice nada de las demás; sin Internet se deja para otro día.
            val problem = answers.onEach { ensureActive() }.takeWhile { it is ErrorResult }.map { (it as ErrorResult).throwable }.toList().takeIf { it.size == urls.size }
            if (problem?.any { it is java.io.IOException } == true) { if (++failed >= 5) break } else failed = 0
        }
    }

    // Con el almacenamiento lleno o dañado fallan, y no es motivo para cerrar la app.
    fun coversSize() = (runCatching { SingletonImageLoader.get(context).diskCache?.size }.getOrNull() ?: 0) + covers.size()
    suspend fun clearCovers() { covers.clear(); runCatching { SingletonImageLoader.get(context).run { memoryCache?.clear(); diskCache?.clear() } } }

    /** Pregunta a GitHub, una vez al día como mucho, si hay una versión nueva. Solo avisa. */
    fun checkUpdate(force: Boolean = false) {
        val now = System.currentTimeMillis()
        if (!force && (!store.checkUpdates || now - store.updateChecked in 0..24 * 3_600_000L)) return
        if (force) updateNote.value = tr("Comprobando…")
        scope.launch {
            runCatching { withContext(Dispatchers.IO) { latestVersion() } }.onSuccess {
                store.latest = it
                store.updateChecked = now
                newVersion.value = it.takeIf { v -> isNewer(v, BuildConfig.VERSION_NAME) }
                if (force) updateNote.value = if (newVersion.value == null) tr("Tienes la última versión.") else null
            }.onFailure { if (force) updateNote.value = tr("No se pudo consultar GitHub. Comprueba tu conexión.") }
        }
    }

    fun dismissUpdate() { store.dismissed = newVersion.value; dismissed.value = newVersion.value }

    fun setTellUpdates(on: Boolean) { tellUpdates.value = on; store.checkUpdates = on }

    fun setLimit(hours: Int) { limit.value = hours; store.limit = hours }

    fun setLook(l: Look) { look.value = l; store.look = l }

    /** Bloques de Inicio, tal como se guardan. Son de cada equipo: no se comparten con el PC. */
    val home = MutableStateFlow(store.home)
    fun setHome(blocks: List<String>) { home.value = blocks; store.home = blocks }

    private var personalItems = store.personal().associateBy { it.key }
    /** Perfiles, listas, ajustes por juego, filtros, temas y código de amigo. */
    val personal = MutableStateFlow(Personal.parse(personalItems.values))
    private var syncedOwn = -1
    private val joining = Mutex()

    /** Se guarda al momento y con la hora, para unirlo después con lo del PC. */
    private fun setPersonal(id: String, item: Pair<String, String>) {
        val known = personalItems[item.first to id]
        if ((known?.data ?: "") == item.second) return
        val now = System.currentTimeMillis()
        adopt(listOf(PersonalItem(item.first, id, item.second, if (known != null && known.at <= now) maxOf(now, known.at + 1) else now)))
        scope.launch { syncPersonal() }
    }

    private fun adopt(items: List<PersonalItem>) {
        keep { store.savePersonal(items) }
        personalItems = personalItems + items.associateBy { it.key }
        val before = personal.value
        personal.value = Personal.parse(personalItems.values)
        val p = local.value ?: return
        val old = before.own(p.game.id); val new = personal.value.own(p.game.id)
        var d = p.detail ?: Detail()
        if (old.mode != new.mode) d = d.copy(mode = new.mode ?: store.consoleMode)
        if (old.note != new.note) d = d.copy(note = new.note)
        if (d != p.detail) { local.value = p.copy(detail = d); save() }
        if (said(local.value!!) != sent) publish() // Discord admite pocos cambios seguidos: solo los que se ven.
    }

    fun save(p: Profile) = setPersonal(p.id, Personal.item(p))
    fun save(l: GameList) = setPersonal(l.id, Personal.item(l))
    fun save(f: GameFilter) = setPersonal(f.id, Personal.item(f))
    fun save(l: SavedLook) = setPersonal(l.id, Personal.item(l))
    fun save(f: Friend) = setPersonal(Personal.FRIEND, Personal.item(f))
    fun save(game: String, own: OwnGame) = setPersonal(game, Personal.item(own))
    /** Un toque cambia de perfil. Si el juego en marcha tiene el suyo, se cambia ese. */
    fun use(p: Profile, game: String? = null) {
        val own = personal.value.own(game)
        if (game != null && own.profile != null) save(game, own.copy(profile = p.id)) else setPersonal(Personal.ACTIVE, Personal.CONFIG to JSONObject().put("p", p.id).toString())
    }
    /** Borra uno propio o devuelve uno de serie a su estado original. */
    fun remove(p: Profile) = setPersonal(p.id, Personal.PROFILE to "")
    fun remove(l: GameList) = setPersonal(l.id, Personal.LIST to "")
    fun remove(f: GameFilter) = setPersonal(f.id, Personal.FILTER to "")
    fun remove(l: SavedLook) = setPersonal(l.id, Personal.LOOK to "")

    /** Une lo personalizado con lo del PC; en cada cosa gana el último cambio. Lo que no se haya tocado mientras tanto queda como diga el PC. */
    private suspend fun syncPersonal() {
        if (pc.connection.value != PcConnection.CONNECTED || pc.ownRevision.value < 0) return
        joining.withLock {
            val sent = personalItems
            runCatching { pc.personal(sent.values) }.onSuccess { (remote, revision) ->
                syncedOwn = revision
                val news = remote.filter { r -> val mine = personalItems[r.key]; if (mine == sent[r.key]) (mine?.data ?: "") != r.data else replaces(mine, r) }
                if (news.isNotEmpty()) adopt(news)
            }
        }
    }

    /** Segundos jugados antes de esta partida. Se cuentan una vez: el texto no debe cambiar a mitad. */
    private var played = 0L
    fun linesOf(p: Profile, game: Game, detail: Detail) = Lines.of(p, game, detail, if (local.value?.game?.id == game.id) played else 0, personal.value.friend.published)

    fun usesPhone() = target.value == Target.PHONE || (target.value == Target.AUTO && pc.connection.value != PcConnection.CONNECTED)

    fun play(game: Game) = act {
        remember(game)
        if (!usesPhone()) {
            pc.ask("play") { put("game", game.toJson()); put("handheld", true) }
            stopLocal()
        } else {
            if (pc.playing.value?.status == Status.PLAYING) pc.ask("stop")
            if (local.value?.let { it.status == Status.PLAYING && it.game.id == game.id } == true) return@act // Ya está en marcha: no se pierde el tiempo.
            startLocal(game)
        }
    }

    fun pause() = act { if (local.value != null) pauseLocal() else pc.ask("pause") }
    fun resume() = act {
        if (local.value != null) {
            if (pc.playing.value?.status == Status.PLAYING) pc.ask("stop") // Nunca publican los dos.
            resumeLocal()
        } else pc.ask("resume") { put("handheld", true) }
    }
    fun stop() = act { if (local.value != null) stopLocal() else pc.ask("stop") }

    /** Pasa la partida del móvil al PC, o al revés, sin perder de vista el juego ni el tiempo que lleva. */
    fun move() = act {
        val now = shown.value ?: return@act
        if (now.source == Source.PHONE) {
            pc.ask("play") { put("game", now.game.toJson()); put("handheld", true); put("elapsed", now.elapsedNow()) }
            // Un PC antiguo no admite los detalles; la partida pasa igual.
            if (now.detail != null && pc.playing.value?.detail != null) pc.detail(now.detail)
            stopLocal()
        } else {
            pc.ask("stop")
            startLocal(now.game, carry = now.elapsedNow())
            now.detail?.let { setDetail(it.copy(docked = false)) }
        }
    }

    /** Cambia el modo de consola, los jugadores o el mensaje sin tocar el tiempo. */
    fun setDetail(new: Detail) {
        val d = new.clean()
        // El modo propio de un juego no debe quedarse para los demás.
        if (personal.value.own(shown.value?.game?.id).mode == null) store.consoleMode = d.mode
        val p = local.value
        if (p == null) { act { pc.detail(d) }; return }
        if (p.detail == d) return
        local.value = p.copy(detail = d)
        save()
        publish()
    }

    /** [wait]: si hay otra orden en curso, espera su turno en vez de perderse. */
    private fun act(wait: Boolean = false, block: suspend () -> Unit) {
        if (busy.value) { if (wait) scope.launch { busy.first { !it }; act(true, block) }; return }
        busy.value = true
        scope.launch {
            try { block() }
            catch (e: kotlinx.coroutines.TimeoutCancellationException) { message.value = tr("El PC no responde.") }
            catch (e: java.io.IOException) { message.value = e.message ?: tr("No se pudo completar.") }
            catch (e: SQLiteException) { message.value = tr("No queda espacio en el móvil: no se pudo guardar.") }
            finally { busy.value = false }
        }
    }

    /** Desde los ajustes rápidos: sigue la partida en pausa o repite el último juego. El servicio ya está en marcha. */
    fun again() {
        if (restore()) resumeLocal() else store.last?.let { remember(it); startLocal(it, service = false) }
        releasePc()
    }

    /** Nunca publican los dos, tampoco si se empieza sin abrir la app. */
    fun releasePc() { scope.launch { if (local.value?.status == Status.PLAYING) pc.release() } }

    private fun startLocal(game: Game, service: Boolean = true, carry: Long = 0) {
        closeSession()
        val now = System.currentTimeMillis()
        uid = UUID.randomUUID().toString()
        began = now
        started = now
        touched = carry
        carried = carry
        store.last = game
        played = store.played(game.id)
        val own = personal.value.own(game.id)
        local.value = Playing(Source.PHONE, Status.PLAYING, game, now - carry, carry, detail = Detail(own.mode ?: store.consoleMode, note = own.note))
        save()
        publish()
        if (service) ContextCompat.startForegroundService(context, Intent(context, PresenceService::class.java))
    }

    fun pauseLocal() {
        val p = local.value?.takeIf { it.status == Status.PLAYING } ?: return
        local.value = p.copy(status = Status.PAUSED, elapsed = p.elapsedNow())
        DiscordDirect.clear()
        save()
    }

    fun resumeLocal() {
        val p = local.value?.takeIf { it.status == Status.PAUSED } ?: return
        started = System.currentTimeMillis()
        local.value = p.copy(status = Status.PLAYING, since = started - p.elapsed)
        touched = p.elapsed
        publish()
        save()
    }

    fun stopLocal() {
        if (local.value == null) return
        closeSession()
        local.value = null
        store.active = null
        DiscordDirect.clear()
        scope.launch { syncHistory() }
    }

    fun publish() { local.value?.let { if (it.status == Status.PLAYING) {
        val s = said(it)
        sent = s
        DiscordDirect.publish(context, scope, it.game, s.first, s.second, if (s.time) it.since else 0, s.link)
    } } }

    /** Lo que se cuenta en Discord, sin el juego ni la hora. */
    private data class Said(val first: String, val second: String, val time: Boolean, val link: Boolean)
    private var sent: Said? = null
    private fun said(p: Playing) = personal.value.profileOf(p.game.id).let { f -> linesOf(f, p.game, p.detail ?: Detail()).let { (a, b) -> Said(a, b, f.time, f.link) } }

    private fun session(p: Playing) = System.currentTimeMillis().let { now -> Session(uid, p.game, began / 1000, now / 1000, (p.elapsedNow(now) - carried) / 1000).sane() }
    private fun closeSession() { local.value?.let { keep { store.saveSession(session(it), closed = true) }; behind = true } }

    /** Con el almacenamiento lleno no se puede guardar, pero la partida sigue y se puede detener. */
    private fun keep(write: () -> Unit) {
        try { write() } catch (e: SQLiteException) { Log.e("S2DP", "Guardar", e); message.value = tr("No queda espacio en el móvil: no se pudo guardar.") }
    }

    /** Lo llama el servicio cada minuto: guarda y, si la partida parece olvidada, la detiene. Devuelve lo jugado si la detuvo. */
    fun minute(): Playing? {
        val p = local.value ?: return null
        if (p.status != Status.PLAYING || !forgotten(p.elapsedNow(), touched, limit.value)) { save(); return null }
        val end = p.copy(elapsed = p.elapsedNow(), status = Status.STOPPED)
        stopLocal()
        return end
    }

    /** Guarda el progreso. */
    fun save() {
        val p = local.value ?: return
        keep { store.saveSession(session(p), closed = false) }
        store.active = JSONObject().put("uid", uid).put("began", began).put("game", p.game.toJson()).put("status", p.status.name).put("since", p.since).put("elapsed", p.elapsed).put("touched", touched).put("carried", carried).put("started", started).put("saved", System.currentTimeMillis()).also { (p.detail ?: Detail()).write(it) }.toString()
    }

    /** Recupera la partida si Android cerró la app. Con la pantalla apagada se guarda cada cuarto de hora, a veces más tarde: hasta 40 minutos se considera la misma. */
    fun restore(show: Boolean = true): Boolean {
        if (local.value != null) return true
        val o = store.active?.let { runCatching { JSONObject(it) }.getOrNull() }
        if (o == null || System.currentTimeMillis() - o.getLong("saved") > 40 * 60_000) {
            keep { store.closeInterrupted(null) }
            store.active = null
            return false
        }
        uid = o.getString("uid")
        began = o.getLong("began")
        touched = o.optLong("touched")
        carried = o.optLong("carried")
        started = o.optLong("started", began)
        local.value = Playing(Source.PHONE, Status.valueOf(o.getString("status")), Game.fromJson(o.getJSONObject("game")), o.getLong("since"), o.getLong("elapsed"), detail = Detail.read(o) ?: Detail(store.consoleMode))
        keep { store.closeInterrupted(uid) }
        played = store.played(local.value!!.game.id)
        if (show) publish()
        return true
    }

    /** Iguala el historial y las fichas de los dos equipos: manda lo pendiente y guarda aquí lo que falte. */
    private suspend fun syncHistory() {
        if (pc.connection.value != PcConnection.CONNECTED) return
        if (pc.historyRevision.value == -2L) runCatching { pc.ask("state") }
        if (pc.historyRevision.value < 0) { sendHistory(); return }
        syncing.withLock {
            var changed = false
            runCatching {
                do {
                    val out = withContext(Dispatchers.IO) { store.outgoing() }
                    val answer = pc.sync(out)
                    if (withContext(Dispatchers.IO) { store.apply(out, answer) }) changed = true
                } while (answer.more || !withContext(Dispatchers.IO) { store.outgoing() }.empty)
            }
            if (changed) { loadCards(); loadRecord() }
        }
    }

    /** Con un PC anterior a la 1.12 las partidas solo viajan del móvil al PC. */
    private suspend fun sendHistory() {
        if (pc.historyRevision.value != -1L) return
        var sent = false
        runCatching {
            // Por partes: un envío muy grande lo rechaza el PC.
            withContext(Dispatchers.IO) { store.sessions("closed=1 AND sent=0", 5000) }.chunked(100).forEach { part ->
                pc.send(part.map { it.sane() })
                withContext(Dispatchers.IO) { store.markSent(part) }
                sent = true
            }
        }
        if (sent && record.value != null) loadRecord() // El historial del PC pudo leerse antes de recibir estas partidas.
    }

    fun pair() {
        val p = pairing.value?.takeIf { !it.working } ?: return
        pairing.value = p.copy(working = true)
        scope.launch { pc.pair(p.link).onSuccess { message.value = tr("Vinculado con {0}", it); pairing.value = null }.onFailure { pairing.value = p.copy(error = it.message ?: tr("No se pudo vincular.")) } }
    }

    fun toggleFavorite(game: Game) {
        saveMarks(marks + (game.id to Mark(game.id !in favorites.value, System.currentTimeMillis())))
        scope.launch { syncFavorites() }
    }

    private fun favoriteIds() = marks.filterValues { it.favorite }.keys
    private fun saveMarks(m: Map<String, Mark>) { marks = m; store.marks = m; favorites.value = favoriteIds() }

    private suspend fun syncFavorites() {
        if (pc.connection.value != PcConnection.CONNECTED || pc.favoritesRevision.value < 0) return
        // Los juegos propios del móvil no existen en el PC.
        runCatching { pc.favorites(marks.filterKeys { it.startsWith("n:") }) }.onSuccess { (remote, revision) ->
            syncedRevision = revision
            val merged = mergeMarks(marks, remote)
            if (merged != marks) saveMarks(merged)
        }
    }

    private fun remember(game: Game) { recent.value = (listOf(game.id) + (recent.value - game.id)).take(20); store.recent = recent.value }

    fun setTarget(t: Target) { target.value = t; store.target = t }

    fun addCustom(title: String, platform: Int, cover: String?) {
        val game = store.addCustom(title, platform, cover)
        games.value = withGame(games.value.orEmpty(), game)
    }

    fun deleteCustom(game: Game) { store.deleteCustom(game); games.value = games.value?.filter { it.id != game.id } }

    // Al final de la clase: lo que se lanza aquí empieza a correr al momento y necesita todo lo declarado arriba.
    init {
        DiscordDirect.account = account
        // Al conectar o desconectar la cuenta con una partida en marcha, se cambia de vía sin perderla.
        scope.launch {
            account.view.map { it.state == DiscordAccount.State.IN }.distinctUntilChanged().drop(1).collect { DiscordDirect.clear(); DiscordDirect.refresh(context); publish() }
        }
        pc.onConnected = { syncedRevision = -1; syncedOwn = -1; syncHistory(); syncFavorites(); syncPersonal() }
        scope.launch { pc.ownRevision.collect { if (it >= 0 && it != syncedOwn) syncPersonal() } }
        scope.launch { pc.historyRevision.collect { if (it >= 0 && it != store.syncRevision) syncHistory() } }
        scope.launch { loadCards() }
        scope.launch { pc.favoritesRevision.collect { if (it >= 0 && it != syncedRevision) syncFavorites() } }
        // Si el PC empieza una partida mientras el móvil publica otra, se queda la más reciente.
        scope.launch {
            pc.playing.collect { remote ->
                val before = pcBefore
                pcBefore = remote
                if (remote?.status == Status.PLAYING && (before?.status != Status.PLAYING || before.game.id != remote.game.id)) pcStarted = if (before == null) remote.since else System.currentTimeMillis()
                val mine = local.value ?: return@collect
                if (busy.value || remote?.status != Status.PLAYING) return@collect
                // Una partida en pausa aquí taparía la que de verdad se ve en el perfil.
                if (mine.status == Status.PAUSED || pcStarted > started) stopLocal() else runCatching { pc.ask("stop") }
            }
        }
    }
}
