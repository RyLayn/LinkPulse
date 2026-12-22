package com.switch2presence.mobile

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.time.LocalDate

class LookTest {
    @Test fun `todos los temas son legibles`() {
        for (tone in listOf(Tone.LIGHT, Tone.DARK, Tone.BLACK)) for (s in Swatch.all + (0..35).map { Swatch.fromHue(it * 10) }) {
            val p = Palette.create(tone, s)
            for (back in listOf(p.bg, p.surface, p.raised)) for (ink in listOf(p.text, p.muted, p.accentText, p.good, p.warn, p.bad)) assertTrue("$tone ${s.id}", ink.contrast(back) >= 4.5)
            assertTrue("$tone ${s.id} botón", p.onAccent.contrast(p.accent) >= 4.5)
            assertTrue("$tone ${s.id} selección", p.text.contrast(p.accentSoft) >= 4.5)
        }
    }

    @Test fun `los temas son los mismos que en el PC`() {
        val cs = java.io.File("../../src/Switch2Presence.Core/Appearance/Palette.cs").readText()
        val pc = Regex("new\\(\"(\\w+)\", \"([^\"]+)\", (true|false), Rgb.Hex\\(0x(\\w+)\\), Rgb.Hex\\(0x(\\w+)\\)\\)").findAll(cs).map { it.groupValues.drop(1) }.toList()
        assertEquals(pc, Swatch.all.map { listOf(it.id, it.name, it.fromGames.toString(), "%06X".format(it.main.v), "%06X".format(it.second.v)) })
    }

    @Test fun `el color del juego sale de su portada`() {
        val pixels = IntArray(300) { 0x1E8C3C } + IntArray(120) { 0xDCB43C } + IntArray(600) { 0x808080 }
        val s = Swatch.fromPixels(pixels)!!
        assertTrue(s.main.hsv().first in 125.0..150.0)
        assertTrue(s.second.hsv().first in 35.0..55.0)
        assertNull(Swatch.fromPixels(IntArray(100) { 0x808080 }))
    }

    @Test fun `en los favoritos gana el último cambio`() {
        val mine = mapOf("a" to Mark(true, 0), "b" to Mark(true, 900), "c" to Mark(false, 100))
        val merged = mergeMarks(mine, mapOf("b" to Mark(false, 500), "c" to Mark(true, 400), "d" to Mark(true, 1)))
        assertEquals(setOf("a", "b", "c", "d"), merged.filterValues { it.favorite }.keys)
        assertEquals(merged, mergeMarks(merged, merged.mapValues { (_, m) -> m.copy(at = m.at + 50) })) // El retraso de la red no cuenta como cambio.
    }

    @Test fun `las novedades de Nintendo se unen en su sitio`() {
        fun doc(id: String, title: String) = JSONObject().put("fs_id", id).put("title", title).put("playable_on_txt", JSONArray(listOf("BEE"))).put("image_url_sq_s", "https://x.eu/a b.jpg").put("dates_released_dts", JSONArray(listOf("2027-03-05T00:00:00Z")))
        val new = parseEntry(catalogLine(doc("9", "Mario\tNuevo"))!!)
        assertEquals(listOf("n:9", "Mario Nuevo", 2, "https://x.eu/a%20b.jpg", "2027-03-05"), listOf(new.id, new.title, new.platform, new.cover, new.released))
        assertNull(catalogLine(JSONObject().put("fs_id", "x").put("title", "Malo")))
        val base = listOf("Alfa", "Mario", "Zelda").mapIndexed { i, t -> Game("n:$i", t, 1, null) }
        assertEquals(listOf("Alfa", "Mario Nuevo", "Mario Viejo", "Zelda"), merge(base, listOf(Game("n:1", "Mario Viejo", 1, null), new)).map { it.title })
        assertEquals(listOf("n:9"), upcoming(listOf(new) + base, LocalDate.of(2027, 1, 1)).map { it.id })
        assertEquals(listOf("n:9"), released(listOf(new) + base, LocalDate.of(2027, 3, 20)).map { it.id })
    }
}
