package com.switch2presence.mobile

import android.content.Context
import org.json.JSONObject
import java.util.Locale

/** Textos en dos idiomas. El español está en el código y hace de clave; assets/en.json tiene su traducción. Manda el idioma del móvil. */
object Lang {
    private var texts: Map<String, String> = emptyMap()
    val english get() = texts.isNotEmpty() && Locale.getDefault().language != "es"

    fun load(context: Context) {
        val o = JSONObject(context.assets.open("en.json").bufferedReader().use { it.readText() })
        texts = o.keys().asSequence().associateWith { o.getString(it) }
    }

    fun find(text: String) = if (english) texts[text] ?: text else text
}

/** Con datos en medio, la clave lleva {0}, {1}… en su lugar. */
fun tr(text: String, vararg data: Any?): String {
    val shown = Lang.find(text)
    return if (data.isEmpty()) shown else Regex("\\{(\\d)\\}").replace(shown) { data[it.groupValues[1].toInt()].toString() }
}
