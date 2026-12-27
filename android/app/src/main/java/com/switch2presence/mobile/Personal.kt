package com.switch2presence.mobile

import org.json.JSONArray
import org.json.JSONObject
import java.util.Base64
import java.util.UUID

/** Una cosa personalizada, tal como se guarda y viaja entre equipos. [data] vacío = borrada. Entre dos equipos gana la más reciente. */
data class PersonalItem(val kind: String, val id: String, val data: String, val at: Long) { val key get() = kind to id }

/** ¿Debe lo recibido sustituir a lo de aquí? Igual que en el PC. */
fun replaces(mine: PersonalItem?, other: PersonalItem, now: Long = System.currentTimeMillis()) =
    if (mine == null) other.data.isNotEmpty() else other.data != mine.data && (other.at > mine.at || mine.at > now)

/** Textos con piezas, como «{consola}, {modo}». La pieza que no tenga nada que decir desaparece con la coma o el guion que la separaba. Igual que en el PC (PresenceLines.cs). */
object Lines {
    const val MAX = 128
    /** Nombre de cada pieza en los dos idiomas. Se guardan en español y se admiten los dos. */
    val pieces = listOf("juego" to "game", "consola" to "console", "modo" to "mode", "jugadores" to "players", "mensaje" to "message", "horas" to "hours", "codigo" to "code")
    private const val GONE = "\uF8FF"
    private val piece = Regex("\\{\\s*(\\p{L}+)\\s*\\}")
    private val marks = Regex("[\uE000-\uF8FF]")
    private val brackets = Regex("[(\\[]\\s*$GONE\\s*[)\\]]")
    private const val SEPARATORS = "[\\s,;:·•|/+&–—-]*"
    private val before = Regex("$SEPARATORS$GONE")
    private val start = Regex("^$GONE+$SEPARATORS")
    private val spaces = Regex("\\s+")

    private fun find(name: String): Pair<String, String>? { val key = normalize(name); return pieces.firstOrNull { it.first == key || it.second == key } }

    fun render(template: String, value: (String) -> String): String {
        val values = ArrayList<Pair<String, Boolean>>()
        var text = piece.replace(marks.replace(template, "")) { m ->
            val p = find(m.groupValues[1]) ?: return@replace m.value // No es una pieza: se queda como está.
            val v = marks.replace(value(p.first), "").trim()
            if (v.isEmpty()) GONE else { values += v to (p.first == "modo"); ('\uE000' + (values.size - 1)).toString() }
        }
        // Los valores entran al final: un guion dentro del mensaje del usuario no es un separador.
        text = start.replace(before.replace(brackets.replace(text, GONE), GONE), "").replace(GONE, "")
        val ready = text
        text = marks.replace(ready) { m ->
            val (v, lower) = values[m.value[0] - '\uE000']
            val last = ready.substring(0, m.range.first).trimEnd().lastOrNull()
            // «Nintendo Switch 2, modo dock»: a mitad de frase va en minúscula.
            if (lower && last != null && last !in ".!?:") v.replaceFirstChar(Char::lowercase) else v
        }
        return spaces.replace(text, " ").trim()
    }

    /** Con el nombre de las piezas en el idioma pedido, para enseñarlo al editar o para guardarlo. */
    fun named(template: String, english: Boolean) = piece.replace(template) { m -> find(m.groupValues[1])?.let { "{" + (if (english) it.second else it.first) + "}" } ?: m.value }

    /** Las dos líneas de un perfil. Vacías si no hay nada que decir. [played]: segundos. */
    fun of(p: Profile, game: Game, d: Detail, played: Long, code: String): Pair<String, String> {
        val value = { piece: String ->
            when (piece) {
                "juego" -> game.title
                "consola" -> game.platformName
                "modo" -> if (d.mode == ConsoleMode.Hidden) "" else if (d.mode == ConsoleMode.Dock || (d.mode == ConsoleMode.Auto && d.docked)) tr("Modo dock") else tr("Modo portátil")
                "jugadores" -> if (d.players > 1) tr("{0} jugadores", d.players) else ""
                "mensaje" -> d.note
                "horas" -> (played / 3600).let { if (it < 1) "" else if (it == 1L) tr("1 hora jugada") else tr("{0} horas jugadas", it) }
                "codigo" -> code
                else -> ""
            }
        }
        return render(tr(p.first), value) to render(tr(p.second), value)
    }
}

/** Qué cuenta la presencia y cómo. Los tres de serie se pueden retocar y también volver a su estado original. */
data class Profile(val id: String, val name: String, val icon: String, val first: String, val second: String, val time: Boolean = true, val link: Boolean = false) {
    val builtIn get() = all.any { it.id == id }
    val shown get() = if (builtIn) tr(name) else name
    companion object {
        const val FULL = "completo"
        const val FIRST = "Jugando en Nintendo Switch 2"
        const val SECOND = "{modo}, {jugadores}, {mensaje}, {codigo}"
        val all = listOf(Profile(FULL, "Completo", "mando", FIRST, SECOND), Profile("discreto", "Discreto", "luna", "{consola}", "", time = false), Profile("amigos", "Con amigos", "amigos", "{consola}, {modo}", "{jugadores}, {mensaje}, {codigo}"))
    }
}

data class GameList(val id: String, val name: String, val icon: String = Glyph.FALLBACK, val color: String = Swatch.all[0].id, val order: Long = 0)

/** Lo propio de un juego: en qué listas está y cómo se publica. Lo que falte se toma de lo general. */
data class OwnGame(val lists: List<String> = emptyList(), val profile: String? = null, val mode: ConsoleMode? = null, val note: String = "") {
    val empty get() = lists.isEmpty() && profile == null && mode == null && note.isEmpty()
}

/** Combinación de condiciones sobre la lista de juegos. Con nombre, queda guardada. [platform]: 1, 2 o 0 = cualquiera. */
data class GameFilter(val id: String = "", val name: String = "", val platform: Int = 0, val state: CardState? = null, val stars: Int = 0, val list: String? = null, val favorites: Boolean = false, val order: Long = 0) {
    val conditions get() = listOf(platform != 0, state != null, stars > 0, list != null, favorites).count { it }
    fun sameAs(o: GameFilter) = copy(id = o.id, name = o.name, order = o.order) == o

    fun matches(g: Game, liked: Set<String>, cards: Map<String, Card>, own: Map<String, OwnGame>): Boolean {
        if (platform != 0 && g.platform != platform || favorites && g.id !in liked) return false
        if (list != null && own[g.id]?.lists?.contains(list) != true) return false
        if (state == null && stars == 0) return true
        val c = cards[g.id]
        return (state == null || (c?.state ?: CardState.NONE) == state) && (c?.rating ?: 0) >= stars
    }
}

data class SavedLook(val id: String, val name: String, val look: Look, val order: Long = 0)
data class Friend(val code: String = "", val show: Boolean = false) { val published get() = if (show) code else "" }

/** Todo lo personalizado, ya leído. No cambia: con cada cambio se crea otro. */
data class Personal(val profiles: List<Profile> = Profile.all, val active: String = Profile.FULL, val friend: Friend = Friend(), val lists: List<GameList> = emptyList(),
    val games: Map<String, OwnGame> = emptyMap(), val filters: List<GameFilter> = emptyList(), val looks: List<SavedLook> = emptyList()) {
    fun own(game: String?) = games[game] ?: OwnGame()
    val profile get() = find(active) ?: profiles[0]
    private fun find(id: String?) = profiles.firstOrNull { it.id == id }
    /** El del juego, si tiene uno propio que aún exista; si no, el elegido para todo. */
    fun profileOf(game: String?) = find(own(game).profile) ?: profile
    fun of(list: String) = games.filterValues { list in it.lists }.keys

    companion object {
        const val PROFILE = "profile"; const val LIST = "list"; const val GAME = "game"; const val FILTER = "filter"; const val LOOK = "look"; const val CONFIG = "config"
        const val FRIEND = "friend"; const val ACTIVE = "active"
        const val MAX_NAME = 40
        private val kinds = setOf(PROFILE, LIST, GAME, FILTER, LOOK, CONFIG)

        fun newId() = UUID.randomUUID().toString().replace("-", "").take(16)
        fun name(text: String?) = cut(text, MAX_NAME)
        fun line(text: String?) = cut(text, Lines.MAX)
        private fun cut(text: String?, max: Int) = text.orEmpty().trim().replace(Regex("\\s+"), " ").let { if (it.length <= max) it else it.take(if (it[max - 1].isHighSurrogate()) max - 1 else max).trimEnd() }

        /** Lo que no se entienda se descarta al llegar. */
        fun valid(i: PersonalItem) = i.id.length in 1..80 && i.data.length <= 4000 && i.kind in kinds && (i.data.isEmpty() || runCatching { JSONObject(i.data) }.isSuccess)

        fun item(p: Profile) = PROFILE to JSONObject().put("n", name(p.name)).put("i", p.icon).put("a", Lines.named(line(p.first), false)).put("b", Lines.named(line(p.second), false)).put("t", p.time).put("l", p.link).toString()
        fun item(l: GameList) = LIST to JSONObject().put("n", name(l.name)).put("i", l.icon).put("c", l.color).put("o", l.order).toString()
        fun item(o: OwnGame) = GAME to if (o.empty) "" else JSONObject().apply { if (o.lists.isNotEmpty()) put("l", JSONArray(o.lists)); putOpt("p", o.profile); putOpt("m", o.mode?.name); if (o.note.isNotEmpty()) put("t", o.note) }.toString()
        fun item(f: GameFilter) = FILTER to JSONObject().put("n", name(f.name)).put("p", f.platform).put("s", f.state?.ordinal ?: -1).put("r", f.stars).putOpt("l", f.list).put("f", f.favorites).put("o", f.order).toString()
        fun item(l: SavedLook) = LOOK to l.look.theme(name(l.name), l.order).toString()
        fun item(f: Friend) = CONFIG to JSONObject().put("c", f.code).put("s", f.show).toString()

        fun parse(items: Collection<PersonalItem>): Personal {
            val profiles = ArrayList<Profile>(); val lists = ArrayList<GameList>(); val games = HashMap<String, OwnGame>(); val filters = ArrayList<GameFilter>(); val looks = ArrayList<SavedLook>()
            var friend = Friend(); var active = Profile.FULL
            for (i in items) if (i.data.isNotEmpty()) runCatching {
                val o = JSONObject(i.data)
                val name = name(o.text("n"))
                when (i.kind) {
                    PROFILE -> if (name.isNotEmpty()) profiles += Profile(i.id, name, o.text("i") ?: Glyph.FALLBACK, line(o.text("a")), line(o.text("b")), o.optBoolean("t", true), o.optBoolean("l"))
                    LIST -> if (name.isNotEmpty()) lists += GameList(i.id, name, o.text("i") ?: Glyph.FALLBACK, o.text("c") ?: Swatch.all[0].id, o.optLong("o"))
                    GAME -> games[i.id] = OwnGame(o.optJSONArray("l")?.let { a -> List(a.length()) { a.optString(it) }.filter(String::isNotEmpty).distinct() }.orEmpty(), o.text("p"), ConsoleMode.entries.firstOrNull { it.name == o.text("m") }, Detail(note = o.text("t").orEmpty()).clean().note)
                    FILTER -> if (name.isNotEmpty()) filters += GameFilter(i.id, name, o.optInt("p").takeIf { it in 1..2 } ?: 0, CardState.entries.getOrNull(o.optInt("s", -1)), o.optInt("r").coerceIn(0, 5), o.text("l"), o.optBoolean("f"), o.optLong("o"))
                    LOOK -> Look.read(o)?.let { (n, look) -> looks += SavedLook(i.id, n, look, o.optLong("o")) }
                    CONFIG -> if (i.id == FRIEND) friend = Friend(friendCode(o.text("c").orEmpty()).orEmpty(), o.optBoolean("s")) else if (i.id == ACTIVE) active = o.text("p") ?: Profile.FULL
                }
            }
            // Los tres de serie, primero y siempre; los propios, por nombre.
            val all = Profile.all.map { b -> profiles.firstOrNull { it.id == b.id } ?: b } + profiles.filter { !it.builtIn }.sortedBy { it.name.lowercase() }
            return Personal(all, active, friend, lists.sortedWith(compareBy({ it.order }, { it.id })), games, filters.sortedWith(compareBy({ it.order }, { it.id })), looks.sortedWith(compareBy({ it.order }, { it.id })))
        }
    }
}

/** Temas que se comparten: una sola palabra que se puede pegar en cualquier chat. Igual que en el PC (Look.cs). */
object Shared {
    const val PREFIX = "LP1."
    private val code = Regex("LP1\\.[A-Za-z0-9_-]{8,2000}")
    fun write(name: String, look: Look): String = PREFIX + Base64.getUrlEncoder().withoutPadding().encodeToString(look.theme(name).toString().toByteArray())
    /** Busca un tema en lo que se haya pegado, aunque venga con más texto alrededor. */
    fun read(text: String?): Pair<String, Look>? = code.findAll(text.orEmpty().take(100_000)).firstNotNullOfOrNull { m -> runCatching { Look.read(JSONObject(String(Base64.getUrlDecoder().decode(m.value.removePrefix(PREFIX))))) }.getOrNull() }
}

/** Bloques de Inicio en el orden elegido. Se guarda «id», o «-id» si está oculto; lo que no se nombre ocupa su sitio de serie. */
object HomeLayout {
    const val WEEK = "semana"; const val CODE = "codigo"; const val RECENT = "recientes"; const val LIKED = "favoritos"; const val PENDING = "pendientes"; const val NEW = "nuevos"; const val SOON = "proximos"; const val LIST = "lista:"
    val default = listOf(WEEK, RECENT, LIKED, CODE, PENDING, NEW, SOON)

    fun of(saved: List<String>, lists: List<String>): List<Pair<String, Boolean>> {
        val own = lists.map { LIST + it }
        val all = ArrayList<Pair<String, Boolean>>()
        for (s in saved) { val id = s.trimStart('-'); if ((id in default || id in own) && all.none { it.first == id }) all += id to !s.startsWith("-") }
        // Uno que llegó con una versión nueva entra detrás del que lo precede de serie.
        default.forEachIndexed { i, id -> if (all.none { it.first == id }) all.add(if (i == 0) 0 else all.indexOfFirst { it.first == default[i - 1] } + 1, id to true) }
        return all + own.filter { o -> all.none { it.first == o } }.map { it to false }
    }
    fun save(blocks: List<Pair<String, Boolean>>) = blocks.map { (id, on) -> if (on) id else "-$id" }
}

/** Dibujos para listas y perfiles, en una cuadrícula de 24. Los mismos en el PC. Iconos de Material Design, de Google (Apache 2.0). */
object Glyph {
    const val FALLBACK = "mando"
    val all = linkedMapOf(
        "mando" to "M21.58,16.09l-1.09-7.66C20.21,6.46,18.52,5,16.53,5H7.47C5.48,5,3.79,6.46,3.51,8.43l-1.09,7.66C2.2,17.63,3.39,19,4.94,19c0.68,0,1.32-0.27,1.8-0.75L9,16h6l2.25,2.25c0.48,0.48,1.13,0.75,1.8,0.75C20.61,19,21.8,17.63,21.58,16.09z M11,11H9v2H8v-2H6v-1h2V8h1v2h2V11z M15,10c-0.55,0-1-0.45-1-1c0-0.55,0.45-1,1-1s1,0.45,1,1C16,9.55,15.55,10,15,10z M17,13c-0.55,0-1-0.45-1-1c0-0.55,0.45-1,1-1s1,0.45,1,1C18,12.55,17.55,13,17,13z",
        "corazon" to "M12,21.35l-1.45-1.32C5.4,15.36,2,12.28,2,8.5C2,5.42,4.42,3,7.5,3c1.74,0,3.41,0.81,4.5,2.09C13.09,3.81,14.76,3,16.5,3C19.58,3,22,5.42,22,8.5c0,3.78-3.4,6.86-8.55,11.54L12,21.35z",
        "estrella" to "M12,17.27L18.18,21l-1.64-7.03L22,9.24l-7.19-0.61L12,2L9.19,8.63L2,9.24l5.46,4.73L5.82,21z",
        "marcador" to "M17,3H7C5.9,3,5.01,3.9,5.01,5L5,21l7-3l7,3V5C19,3.9,18.1,3,17,3z",
        "amigos" to "M16,11c1.66,0,2.99-1.34,2.99-3S17.66,5,16,5c-1.66,0-3,1.34-3,3S14.34,11,16,11z M8,11c1.66,0,2.99-1.34,2.99-3S9.66,5,8,5C6.34,5,5,6.34,5,8S6.34,11,8,11z M8,13c-2.33,0-7,1.17-7,3.5V19h14v-2.5C15,14.17,10.33,13,8,13z M16,13c-0.29,0-0.62,0.02-0.97,0.05c1.16,0.84,1.97,1.97,1.97,3.45V19h6v-2.5C23,14.17,18.33,13,16,13z",
        "casa" to "M10,20v-6h4v6h5v-8h3L12,3L2,12h3v8H10z",
        "viaje" to "M21,16v-2l-8-5V3.5C13,2.67,12.33,2,11.5,2S10,2.67,10,3.5V9l-8,5v2l8-2.5V19l-2,1.5V22l3.5-1l3.5,1v-1.5L13,19v-5.5L21,16z",
        "luna" to "M12,3c-4.97,0-9,4.03-9,9s4.03,9,9,9s9-4.03,9-9c0-0.46-0.04-0.92-0.1-1.36c-0.98,1.37-2.58,2.26-4.4,2.26c-2.98,0-5.4-2.42-5.4-5.4c0-1.81,0.89-3.42,2.26-4.4C12.92,3.04,12.46,3,12,3z",
        "taza" to "M20,3H4v10c0,2.21,1.79,4,4,4h6c2.21,0,4-1.79,4-4v-3h2c1.11,0,2-0.9,2-2V5C22,3.89,21.11,3,20,3z M20,8h-2V5h2V8z M2,21h18v-2H2V21z",
        "rayo" to "M7,2v11h3v9l7-12h-4l4-8H7z",
        "fuego" to "M13.5,0.67c0,0,0.74,2.65,0.74,4.8c0,2.06-1.35,3.73-3.41,3.73c-2.07,0-3.63-1.67-3.63-3.73l0.03-0.36C5.21,7.51,4,10.62,4,14c0,4.42,3.58,8,8,8s8-3.58,8-8C20,8.61,17.41,3.8,13.5,0.67z M11.71,19c-1.78,0-3.22-1.4-3.22-3.14c0-1.62,1.05-2.76,2.81-3.12c1.77-0.36,3.6-1.21,4.62-2.58c0.39,1.29,0.59,2.65,0.59,4.04C16.51,16.85,14.36,19,11.71,19z",
        "trofeo" to "M19,5h-2V3H7v2H5C3.9,5,3,5.9,3,7v1c0,2.55,1.92,4.63,4.39,4.94c0.63,1.5,1.98,2.63,3.61,2.96V19H7v2h10v-2h-4v-3.1c1.63-0.33,2.98-1.46,3.61-2.96C19.08,12.63,21,10.55,21,8V7C21,5.9,20.1,5,19,5z M5,8V7h2v3.82C5.84,10.4,5,9.3,5,8z M19,8c0,1.3-0.84,2.4-2,2.82V7h2V8z",
        "musica" to "M12,3v10.55c-0.59-0.34-1.27-0.55-2-0.55c-2.21,0-4,1.79-4,4s1.79,4,4,4s4-1.79,4-4V7h4V3H12z",
        "bandera" to "M14.4,6L14,4H5v17h2v-7h5.6l0.4,2h7V6H14.4z",
        "ojo" to "M12,4.5C7,4.5,2.73,7.61,1,12c1.73,4.39,6,7.5,11,7.5s9.27-3.11,11-7.5C21.27,7.61,17,4.5,12,4.5z M12,17c-2.76,0-5-2.24-5-5s2.24-5,5-5s5,2.24,5,5S14.76,17,12,17z M12,9c-1.66,0-3,1.34-3,3s1.34,3,3,3s3-1.34,3-3S13.66,9,12,9z"
    )
    val names = mapOf("mando" to "Mando", "corazon" to "Corazón", "estrella" to "Estrella", "marcador" to "Marcador", "amigos" to "Amigos", "casa" to "Casa", "viaje" to "Viaje", "luna" to "Luna", "taza" to "Taza", "rayo" to "Rayo", "fuego" to "Fuego", "trofeo" to "Trofeo", "musica" to "Música", "bandera" to "Bandera", "ojo" to "Ojo")
}
