package com.switch2presence.mobile

import org.json.JSONObject
import java.text.Normalizer
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.Locale
import kotlin.math.roundToInt

data class Game(val id: String, val title: String, val platform: Int, val cover: String?, val alt: String? = null, val publisher: String? = null, val released: String? = null, val searchKey: String = normalize(title)) {
    val custom get() = id.startsWith("c:")
    /** Las fechas ISO se comparan como texto. */
    fun upcoming(today: String) = released != null && released > today
    val platformName get() = if (platform == 2) "Nintendo Switch 2" else "Nintendo Switch"

    fun toJson(): JSONObject = JSONObject().put("id", id).put("title", title).put("platform", platform).putOpt("cover", cover).putOpt("alt", alt)

    companion object {
        fun fromJson(o: JSONObject) = Game(o.getString("id"), o.getString("title"), o.optInt("platform", 2), o.text("cover"), o.text("alt"))
    }
}

/** optString devuelve "null" para los nulos de JSON. */
fun JSONObject.text(key: String): String? = if (isNull(key)) null else optString(key).ifEmpty { null }

/** Igual que en el PC: sin acentos, símbolos ni mayúsculas. */
fun normalize(text: String): String {
    val sb = StringBuilder(text.length)
    var space = false
    for (ch in Normalizer.normalize(text, Normalizer.Form.NFD)) {
        if (Character.getType(ch) == Character.NON_SPACING_MARK.toInt() || ch in "'’™®") continue
        if (ch.isLetterOrDigit()) {
            if (space && sb.isNotEmpty()) sb.append(' ')
            sb.append(ch.lowercaseChar())
            space = false
        } else space = true
    }
    return sb.toString()
}

/** Una línea del catálogo preparado al compilar: identificador, consola, título, clave de búsqueda, portadas, editora y fecha. */
fun parseEntry(line: String, shared: HashMap<String, String> = HashMap()): Game {
    var from = 0
    fun next(): String {
        val tab = line.indexOf('\t', from)
        val part = if (tab < 0) line.substring(from) else line.substring(from, tab)
        from = tab + 1
        return part
    }
    // Editoras y fechas se repiten miles de veces: se guarda una sola copia de cada una.
    fun once(text: String) = if (text.isEmpty()) null else shared.getOrPut(text) { text }
    val id = "n:" + next(); val platform = next().toInt(); val title = next(); val key = next()
    return Game(id, title, platform, next().ifEmpty { null }, next().ifEmpty { null }, once(next()), once(next()), key)
}

/** Los juegos con esos identificadores, en ese orden. */
fun pick(games: List<Game>, ids: List<String>): List<Game> {
    if (ids.isEmpty()) return emptyList()
    val order = ids.withIndex().associate { (i, id) -> id to i }
    return games.filter { it.id in order }.sortedBy { order[it.id] }
}

/** Lo jugado hace poco, también lo que llega del PC. Lo último abierto aquí va primero: su partida aún puede estar en marcha. */
fun recents(here: List<String>, sessions: List<Session>): List<String> = (here.take(1) + sessions.map { it.game.id } + here).distinct().take(20)

/** Inserta un juego en una lista ya ordenada. */
fun withGame(games: List<Game>, game: Game): List<Game> = ArrayList<Game>(games.size + 1).apply {
    addAll(games)
    val at = games.binarySearchBy(game.searchKey) { it.searchKey }
    add(if (at < 0) -at - 1 else at, game)
}

/** Recién salidos (tres meses, del más nuevo al más antiguo) o por salir (del más cercano al más lejano). */
fun released(games: List<Game>, today: LocalDate): List<Game> {
    val from = today.minusDays(90).toString(); val to = today.toString()
    return games.filter { it.released != null && it.released >= from && it.released <= to }.sortedByDescending { it.released }
}
fun upcoming(games: List<Game>, today: LocalDate): List<Game> = today.toString().let { t -> games.filter { it.upcoming(t) }.sortedBy { it.released } }

fun search(games: List<Game>, text: String): List<Game> {
    val key = normalize(text)
    if (key.isEmpty()) return games
    val words = key.split(' ')
    return games.filter { g -> words.all { it in g.searchKey } }
        .sortedBy { if (it.searchKey == key) 0 else if (it.searchKey.startsWith(key)) 1 else if (key in it.searchKey) 2 else 3 }
}

/** Solo URL https públicas: Discord descarga la portada desde Internet. */
fun coverProblem(url: String): String? {
    if (url.isBlank()) return null
    val uri = runCatching { java.net.URI(url.trim()) }.getOrNull()
    val host = uri?.host
    return when {
        uri?.scheme != "https" || host == null -> tr("Debe ser una dirección que empiece por https://")
        url.length > 240 -> tr("La dirección es demasiado larga (máximo 240 caracteres).")
        host == "localhost" || isPrivateAddress(host) -> tr("Debe ser una dirección de Internet; Discord no puede ver tu red.")
        else -> null
    }
}

fun isPrivateAddress(host: String): Boolean {
    val b = host.split('.').map { it.toIntOrNull() ?: return false }
    if (b.size != 4 || b.any { it !in 0..255 }) return false
    return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] in 16..31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
}

/** Discord admite entre 2 y 128 bytes por campo. Corta sin partir caracteres. */
fun fit(text: String): String {
    val t = text.trim()
    if (t.length < 2) return t.padEnd(2, '\u200B')
    if (t.toByteArray().size <= 128) return t
    val sb = StringBuilder()
    var bytes = 0
    t.codePoints().forEach { cp ->
        val s = String(Character.toChars(cp))
        val n = s.toByteArray().size
        if (bytes >= 0 && bytes + n <= 125) { sb.append(s); bytes += n } else bytes = -1
    }
    return sb.toString().trimEnd() + "…"
}

enum class Status { STOPPED, PLAYING, PAUSED }

/** Cómo se usa la consola. En automático, este móvil publica «portátil» y el PC decide según la capturadora. Los nombres viajan al PC. */
enum class ConsoleMode(private val es: String) { Auto("Automático"), Dock("Dock"), Handheld("Portátil"), Hidden("No mostrar");
    val label get() = tr(es)
}

/** Detalles opcionales de la partida. [docked]: el PC recibe la consola por la capturadora. */
data class Detail(val mode: ConsoleMode = ConsoleMode.Auto, val players: Int = 1, val note: String = "", val docked: Boolean = false) {
    /** Segunda línea en Discord, o null si no hay nada que añadir. Igual que en el PC. */
    fun text(friendCode: String = "") = listOfNotNull(
        if (mode == ConsoleMode.Hidden) null else if (mode == ConsoleMode.Dock || (mode == ConsoleMode.Auto && docked)) tr("Modo dock") else tr("Modo portátil"),
        if (players > 1) tr("{0} jugadores", players) else null, note.ifEmpty { null }, friendCode.ifEmpty { null }).joinToString().ifEmpty { null }
    fun clean() = copy(players = players.coerceIn(1, 99), note = note.trim().replace(Regex("\\s+"), " ").let { if (it.length > 60) it.take(if (it[59].isHighSurrogate()) 59 else 60).trimEnd() else it })

    fun write(o: JSONObject): JSONObject = o.put("console", mode.name).put("players", players).put("note", note)
    companion object {
        /** Null con un PC anterior a la 1.9, que no lo admite. */
        fun read(o: JSONObject) = if (!o.has("console")) null else Detail(runCatching { ConsoleMode.valueOf(o.getString("console")) }.getOrDefault(ConsoleMode.Auto), o.optInt("players", 1), o.optString("note"), o.optBoolean("docked")).clean()
    }
}

/** «SW-1234-5678-9012», vacío si se dejó en blanco, o null si no son doce cifras. */
fun friendCode(text: String): String? {
    val digits = text.filter { it in '0'..'9' }
    val rest = text.uppercase().filter { it !in '0'..'9' && it != ' ' && it != '-' }
    if (digits.isEmpty() && rest.isEmpty()) return ""
    return if (digits.length == 12 && (rest.isEmpty() || rest == "SW")) "SW-" + digits.chunked(4).joinToString("-") else null
}

/** Quién muestra la actividad en Discord. */
enum class Source { PHONE, PC }
enum class Target(private val es: String) { AUTO("Automático"), PC("Siempre el PC"), PHONE("Siempre este móvil");
    val label get() = tr(es)
}

/** Lo que se está mostrando, venga del móvil o del PC. [since] es la hora de inicio equivalente, sin pausas. */
data class Playing(val source: Source, val status: Status, val game: Game, val since: Long, val elapsed: Long, val handheld: Boolean = true, val published: Boolean = false, val detail: Detail? = null) {
    fun elapsedNow(now: Long = System.currentTimeMillis()) = if (status == Status.PLAYING) (now - since).coerceAtLeast(0) else elapsed
}

/** Favorito y momento de su último cambio (ms); 0 si es anterior a la sincronización. */
data class Mark(val favorite: Boolean, val at: Long)

/** Une los favoritos propios con los del PC: en cada juego gana el último cambio. */
fun mergeMarks(mine: Map<String, Mark>, remote: Map<String, Mark>): Map<String, Mark> = mine + remote.filter { (id, r) ->
    val known = mine[id] ?: Mark(false, 0)
    r.favorite != known.favorite && (r.at > known.at || known.at > System.currentTimeMillis())
}

/** [pcId]: identificador en el historial del PC, si viene de allí. */
data class Session(val uid: String, val game: Game, val start: Long, val end: Long, val seconds: Long, val pcId: Long? = null)
/** Un PC anterior a la 1.8 no identifica sus partidas; sin una clave distinta para cada fila, la lista cerraría la app. */
fun Session.key(row: Int): Any = pcId ?: uid.ifEmpty { "fila $row" }
/** Solo se puede borrar lo que está identificado. */
val Session.removable get() = pcId != null || uid.isNotEmpty()
/** Lo que el usuario marca en la ficha. El orden viaja al PC. */
enum class CardState(private val es: String) { NONE("Sin marcar"), PENDING("Pendiente"), PLAYING("Jugando"), FINISHED("Terminado"), DROPPED("Abandonado");
    val label get() = tr(es)
}

/** Ficha de un juego. [rating]: de 1 a 5, 0 sin nota. [at]: último cambio (ms); entre dos equipos gana el más reciente. */
data class Card(val game: Game, val state: CardState = CardState.NONE, val rating: Int = 0, val note: String = "", val at: Long = 0) {
    val empty get() = state == CardState.NONE && rating == 0 && note.isEmpty()
    fun same(o: Card) = state == o.state && rating == o.rating && note == o.note
    val line get() = listOf(if (state == CardState.NONE) "" else state.label, if (rating == 0) "" else "★".repeat(rating) + "☆".repeat(5 - rating)).filter { it.isNotEmpty() }.joinToString("  ")
    fun toJson(now: Long): JSONObject = game.toJson().put("status", state.ordinal).put("rating", rating).put("note", note).put("ago", (now - at).coerceAtLeast(0))
    companion object {
        const val MAX_NOTE = 500
        fun fromJson(o: JSONObject, now: Long) = Card(Game.fromJson(o), CardState.entries.getOrElse(o.optInt("status")) { CardState.NONE }, o.optInt("rating").coerceIn(0, 5), o.text("note").orEmpty().take(MAX_NOTE), now - o.optLong("ago").coerceAtLeast(0))
    }
}

/** ¿Debe la ficha recibida sustituir a la de aquí? */
fun replaces(mine: Card?, remote: Card, now: Long = System.currentTimeMillis()) = if (mine == null) !remote.empty else (remote.at > mine.at || mine.at > now) && !remote.same(mine) // Una fecha futura la puso un reloj adelantado.

/** Lo pendiente de enviar al PC, y lo que responde. */
data class Outgoing(val deleted: List<String>, val sessions: List<Session>, val cards: List<Card>) { val empty get() = deleted.isEmpty() && sessions.isEmpty() && cards.isEmpty() }
data class Incoming(val store: String, val revision: Long, val more: Boolean, val deleted: List<String>, val sessions: List<Session>, val cards: List<Card>)

data class GameTotal(val game: Game, val sessions: Int, val seconds: Long)

/** Historial con su resumen. [days]: segundos de cada uno de los últimos siete días, el de hoy al final. */
data class HistoryData(val sessions: List<Session>, val days: List<Long>, val top: List<GameTotal>, val total: Long, val count: Int, val games: Int, val fromPc: Boolean = false, val streak: Int = 0)

/** Resume las partidas. La que pasa de medianoche se reparte entre los días que duró. */
fun summarize(all: List<Session>, today: LocalDate, zone: ZoneId, fromPc: Boolean = false): HistoryData {
    val days = LongArray(7)
    val edges = LongArray(8) { today.plusDays(it - 6L).atStartOfDay(zone).toEpochSecond() }
    for (s in all) {
        val end = maxOf(s.end, s.start + s.seconds)
        for (i in 0..6) { val part = minOf(end, edges[i + 1]) - maxOf(s.start, edges[i]); if (part > 0) days[i] += Math.round(s.seconds * (part.toDouble() / (end - s.start))) }
    }
    // De la más reciente a la más antigua: el nombre y la portada son los últimos.
    val top = all.groupBy { it.game.id }.values.map { l -> GameTotal(l.maxBy { it.start }.game, l.size, l.sumOf { it.seconds }) }.sortedByDescending { it.seconds }
    return HistoryData(all, days.toList(), top, all.sumOf { it.seconds }, all.size, top.size, fromPc, streak(all, today, zone))
}

/** Lo jugado en un día: cuánto, en cuántas partidas y entre qué horas (segundos Unix). */
data class PlayDay(val day: LocalDate, val seconds: Long, val sessions: Int, val from: Long, val to: Long)

/** Agrupa las partidas por días, del más reciente al más antiguo. La que pasa de medianoche se reparte, y la suma es exacta. Igual que en el PC. */
fun playDays(all: List<Session>, zone: ZoneId): List<PlayDay> {
    val days = HashMap<LocalDate, PlayDay>()
    for (s in all) {
        val end = maxOf(s.end, s.start + s.seconds)
        var at = s.start; var given = 0L
        do {
            val day = Instant.ofEpochSecond(at).atZone(zone).toLocalDate()
            val cut = minOf(end, day.plusDays(1).atStartOfDay(zone).toEpochSecond())
            val upTo = if (cut >= end) s.seconds else Math.round(s.seconds * ((cut - s.start).toDouble() / (end - s.start)))
            val d = days[day]
            days[day] = if (d == null) PlayDay(day, upTo - given, 1, at, cut) else PlayDay(day, d.seconds + upTo - given, d.sessions + 1, minOf(d.from, at), maxOf(d.to, cut))
            at = cut; given = upTo
        } while (at < end)
    }
    return days.values.sortedByDescending { it.day }
}

/** Días seguidos con partida, contando hasta hoy o, si hoy aún no se ha jugado, hasta ayer. */
fun streak(all: List<Session>, today: LocalDate, zone: ZoneId): Int {
    val days = HashSet<LocalDate>()
    for (s in all) if (s.seconds > 0) {
        var d = Instant.ofEpochSecond(s.start).atZone(zone).toLocalDate()
        // El último segundo jugado: una partida que acaba justo a medianoche no cuenta para el día siguiente.
        val last = Instant.ofEpochSecond(maxOf(s.end, s.start + s.seconds) - 1).atZone(zone).toLocalDate()
        while (d <= last) { days += d; d = d.plusDays(1) }
    }
    var d = if (today in days) today else today.minusDays(1)
    var n = 0
    while (d in days) { n++; d = d.minusDays(1) }
    return n
}

/** Partida olvidada: demasiadas horas seguidas desde que el usuario la tocó por última vez. */
fun forgotten(elapsed: Long, touched: Long, hours: Int) = hours > 0 && elapsed - touched >= hours * 3_600_000L

/** Compara «v1.8.0» con la versión instalada. Lo que no sea una versión se ignora. */
fun isNewer(latest: String?, current: String): Boolean {
    fun read(t: String?) = Regex("[vV]?(\\d{1,6})\\.(\\d{1,6})\\.(\\d{1,6})").matchEntire(t.orEmpty().trim())?.groupValues?.drop(1)?.map { it.toInt() }
    val a = read(latest) ?: return false; val b = read(current) ?: return false
    return a.zip(b).firstOrNull { (x, y) -> x != y }?.let { (x, y) -> x > y } ?: false
}

/** Sesión que el PC siempre acepta: si alguien cambia la hora del móvil a mitad de partida, el final no puede quedar antes del principio. */
fun Session.sane(): Session { val last = end.coerceAtLeast(start); return copy(end = last, seconds = seconds.coerceIn(0, last - start)) }

fun deviceName(maker: String, model: String) = if (model.startsWith(maker, true)) model.replaceFirstChar(Char::uppercase) else "${maker.replaceFirstChar(Char::uppercase)} $model"

fun clock(ms: Long): String { val s = ms / 1000; return "%02d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) }
fun duration(seconds: Long): String = if (seconds < 60) "$seconds s" else if (seconds < 3600) "${seconds / 60} min" else if (seconds / 60 % 60 == 0L) "${seconds / 3600} h" else "${seconds / 3600} h ${seconds / 60 % 60} min"
/** Una sola unidad, para sitios estrechos: «45 min», «1,5 h». */
fun brief(seconds: Long): String {
    if (seconds < 60) return "$seconds s"
    if (seconds < 3570) return "${(seconds / 60.0).roundToInt()} min"
    val tenths = (seconds / 360.0).roundToInt()
    return if (tenths < 100 && tenths % 10 != 0) String.format(Locale.ROOT, if (Lang.english) "%d.%d h" else "%d,%d h", tenths / 10, tenths % 10) else "${(seconds / 3600.0).roundToInt()} h"
}
