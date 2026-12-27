package com.switch2presence.mobile

import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.time.Instant
import java.time.temporal.ChronoUnit

/** Una ficha de la web de Nintendo Europa, en el formato de línea del catálogo incluido. Null si no sirve. */
fun catalogLine(d: JSONObject): String? {
    fun clean(s: String) = s.replace(Regex("[\\t\\r\\n]+"), " ").trim()
    val id = d.text("fs_id") ?: return null
    if (!id.all { it.isDigit() }) return null
    val title = clean(d.text("title").orEmpty()).replace(Regex(" {2,}"), " ")
    if (title.isEmpty()) return null
    val covers = listOf("image_url_sq_s", "image_url_h2x1_s", "image_url_h16x9_s").mapNotNull { d.text(it)?.replace(" ", "%20") }.filter { it.startsWith("https://") }
    val on = d.optJSONArray("playable_on_txt")
    val switch2 = on != null && (0 until on.length()).any { on.optString(it) == "BEE" }
    val date = d.optJSONArray("dates_released_dts")?.optString(0).orEmpty().take(10)
    return listOf(id, if (switch2) "2" else "1", title, normalize(title), covers.getOrElse(0) { "" }, covers.getOrElse(1) { "" }, clean(d.text("publisher").orEmpty()), date).joinToString("\t")
}

/** Une dos listas ordenadas; las fichas nuevas sustituyen a las que ya estaban. */
fun merge(base: List<Game>, news: List<Game>): List<Game> {
    if (news.isEmpty()) return base
    val replaced = news.mapTo(HashSet()) { it.id }
    val extra = news.sortedBy { it.searchKey }
    val out = ArrayList<Game>(base.size + extra.size)
    var next = 0
    for (g in base) {
        if (g.id in replaced) continue
        while (next < extra.size && extra[next].searchKey < g.searchKey) out += extra[next++]
        out += g
    }
    while (next < extra.size) out += extra[next++]
    return out
}

/** Fichas añadidas o cambiadas por Nintendo desde que se compiló la app. Se guardan aparte del catálogo incluido. */
class CatalogUpdates(private val file: File) {
    /** Las del archivo, por identificador. */
    private fun read(): LinkedHashMap<String, String> = LinkedHashMap<String, String>().apply {
        if (file.exists()) file.forEachLine { if (it.count { c -> c == '\t' } == 7) put(it.substringBefore('\t'), it) }
    }

    fun games(): List<Game> = read().values.mapNotNull { runCatching { parseEntry(it) }.getOrNull() }

    fun clear() { file.delete() }

    /** Pide solo lo cambiado desde [since] y lo añade. Devuelve cuántas fichas llegaron. */
    fun download(since: Instant): Int {
        val lines = read()
        var start = 0
        var received = 0
        do {
            val page = get(since, start)
            val docs = page.getJSONArray("docs")
            for (i in 0 until docs.length()) catalogLine(docs.getJSONObject(i))?.let { lines[it.substringBefore('\t')] = it; received++ }
            start += ROWS
        } while (start < page.getInt("numFound"))
        if (received > 0) {
            val temp = File(file.path + ".tmp")
            temp.bufferedWriter().use { w -> lines.values.forEach { w.write(it); w.write("\n") } }
            if (!temp.renameTo(file)) throw IOException(tr("No se pudo guardar el catálogo"))
        }
        return received
    }

    private fun get(since: Instant, start: Int): JSONObject {
        fun q(s: String) = URLEncoder.encode(s, "UTF-8")
        val filter = "type:GAME AND system_type:nintendoswitch* AND change_date:[${since.truncatedTo(ChronoUnit.SECONDS)} TO *]"
        val fields = "fs_id,title,publisher,playable_on_txt,image_url_sq_s,image_url_h2x1_s,image_url_h16x9_s,dates_released_dts"
        val c = URL("https://searching.nintendo-europe.com/es/select?q=*&fq=${q(filter)}&fl=${q(fields)}&sort=${q("fs_id asc")}&start=$start&rows=$ROWS&wt=json").openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 10_000
            c.readTimeout = 30_000
            if (c.responseCode != 200) throw IOException(tr("Nintendo respondió {0}", c.responseCode))
            return JSONObject(c.inputStream.bufferedReader().readText()).getJSONObject("response")
        } finally { c.disconnect() }
    }

    private companion object { const val ROWS = 1000 }
}

/** Última versión publicada en GitHub. La página de descarga es fija: no se usa ninguna dirección recibida. */
const val RELEASES = "https://github.com/RyLayn/LinkPulse/releases/latest"
fun latestVersion(): String {
    val c = URL("https://api.github.com/repos/RyLayn/LinkPulse/releases/latest").openConnection() as HttpURLConnection
    try {
        c.connectTimeout = 10_000
        c.readTimeout = 15_000
        c.setRequestProperty("User-Agent", "LinkPulse")
        if (c.responseCode != 200) throw IOException(tr("GitHub respondió {0}", c.responseCode))
        val tag = JSONObject(c.inputStream.bufferedReader().readText()).optString("tag_name").trim().removePrefix("v")
        if (!Regex("\\d{1,6}\\.\\d{1,6}\\.\\d{1,6}").matches(tag)) throw IOException(tr("GitHub no indicó la versión"))
        return tag
    } finally { c.disconnect() }
}
