package com.switch2presence.mobile

import org.json.JSONObject
import java.text.Normalizer
import java.time.LocalDate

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
        uri?.scheme != "https" || host == null -> "Debe ser una dirección que empiece por https://"
        url.length > 240 -> "La dirección es demasiado larga (máximo 240 caracteres)."
        host == "localhost" || isPrivateAddress(host) -> "Debe ser una dirección de Internet; Discord no puede ver tu red."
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

/** Quién muestra la actividad en Discord. */
enum class Source { PHONE, PC }
enum class Target(val label: String) { AUTO("Automático"), PC("Siempre el PC"), PHONE("Siempre este móvil") }

/** Lo que se está mostrando, venga del móvil o del PC. [since] es la hora de inicio equivalente, sin pausas. */
data class Playing(val source: Source, val status: Status, val game: Game, val since: Long, val elapsed: Long, val handheld: Boolean = true, val published: Boolean = false, val note: String = "") {
    fun elapsedNow(now: Long = System.currentTimeMillis()) = if (status == Status.PLAYING) (now - since).coerceAtLeast(0) else elapsed
}

/** Favorito y momento de su último cambio (ms); 0 si es anterior a la sincronización. */
data class Mark(val favorite: Boolean, val at: Long)

/** Une los favoritos propios con los del PC: en cada juego gana el último cambio. */
fun mergeMarks(mine: Map<String, Mark>, remote: Map<String, Mark>): Map<String, Mark> = mine + remote.filter { (id, r) ->
    val known = mine[id] ?: Mark(false, 0)
    r.favorite != known.favorite && r.at > known.at
}

data class Session(val uid: String, val game: Game, val start: Long, val end: Long, val seconds: Long)

/** Sesión que el PC siempre acepta: si alguien cambia la hora del móvil a mitad de partida, el final no puede quedar antes del principio. */
fun Session.sane(): Session { val last = end.coerceAtLeast(start); return copy(end = last, seconds = seconds.coerceIn(0, last - start)) }

fun deviceName(maker: String, model: String) = if (model.startsWith(maker, true)) model.replaceFirstChar(Char::uppercase) else "${maker.replaceFirstChar(Char::uppercase)} $model"

fun clock(ms: Long): String { val s = ms / 1000; return "%02d:%02d:%02d".format(s / 3600, s / 60 % 60, s % 60) }
fun duration(seconds: Long): String = if (seconds < 60) "$seconds s" else if (seconds < 3600) "${seconds / 60} min" else "${seconds / 3600} h ${seconds / 60 % 60} min"
