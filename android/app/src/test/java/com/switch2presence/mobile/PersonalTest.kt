package com.switch2presence.mobile

import org.junit.Assert.*
import org.junit.Test

/** Debe comportarse como PersonalTests.cs: los dos equipos comparten estos datos. */
class PersonalTest {
    private val zelda = Game("n:1", "Zelda", 2, null)

    @Test fun piezas() {
        val d = Detail(ConsoleMode.Dock, 3, "Copa - final")
        fun line(t: String, code: String = "") = Lines.of(Profile("x", "X", "mando", t, ""), zelda, d, 12 * 3600 + 50, code).first
        assertEquals("Modo dock, 3 jugadores, Copa - final", line("{modo}, {jugadores}, {mensaje}"))
        assertEquals("Modo dock · 3 jugadores", line("{ MODE } · {players}"))
        assertEquals("Modo dock", line("{codigo}, {modo}"))
        assertEquals("Nintendo Switch 2, modo dock", line("{consola}, {modo}"))
        assertEquals("Hola. Modo dock", line("Hola. {modo}"))
        assertEquals("Modo dock - Nintendo Switch 2", line("{modo} - {código} - {consola}"))
        assertEquals("Zelda", line("{juego} ({codigo})"))
        assertEquals("Zelda (SW-1)", line("{juego} ({codigo})", "SW-1"))
        assertEquals("", line("{codigo}"))
        assertEquals("Con {otra} cosa", line("Con {otra} cosa"))
        assertEquals("Hola 12 horas jugadas", line("  Hola   {horas} "))
        assertEquals("{mode} y {otra}", Lines.named("{modo} y {otra}", true))
        assertEquals("{modo}", Lines.named("{mode}", false))
    }

    @Test fun ida_y_vuelta() {
        val items = listOf(
            "p" to Personal.item(Profile("p", "  Mi   perfil ", "luna", "{console}", "x", time = false, link = true)), "l" to Personal.item(GameList("l", "Viaje", "viaje", "verde", 5)),
            "n:1" to Personal.item(OwnGame(listOf("l"), "p", ConsoleMode.Dock, "Hola")), "f" to Personal.item(GameFilter("f", "Buenos", 2, CardState.PENDING, 4, "l", true, 3)),
            Personal.FRIEND to Personal.item(Friend("SW-1234-5678-9012", true)), Personal.ACTIVE to (Personal.CONFIG to "{\"p\":\"p\"}"))
            .map { (id, i) -> PersonalItem(i.first, id, i.second, 9) }
        assertTrue(items.all(Personal::valid))
        val p = Personal.parse(items)
        assertEquals(Profile("p", "Mi perfil", "luna", "{consola}", "x", time = false, link = true), p.profile)
        assertEquals(OwnGame(listOf("l"), "p", ConsoleMode.Dock, "Hola"), p.own("n:1"))
        assertEquals(setOf("n:1"), p.of("l"))
        assertEquals("SW-1234-5678-9012", p.friend.published)
        val f = p.filters.single()
        assertEquals(GameFilter("f", "Buenos", 2, CardState.PENDING, 4, "l", true, 3), f)
        val card = Card(zelda, CardState.PENDING, 4)
        assertTrue(f.matches(zelda, setOf("n:1"), mapOf("n:1" to card), p.games))
        assertFalse(f.matches(zelda, emptySet(), mapOf("n:1" to card), p.games))
        assertFalse(f.matches(zelda, setOf("n:1"), mapOf("n:1" to card.copy(rating = 3)), p.games))
        assertTrue(GameFilter(state = CardState.NONE).matches(zelda, emptySet(), emptyMap(), emptyMap()))
    }

    @Test fun lo_dañado_no_estorba() {
        val p = Personal.parse(listOf(PersonalItem("list", "a", "{", 1), PersonalItem("profile", "completo", "{\"n\":\"\"}", 1), PersonalItem("game", "g", "{\"m\":\"Nada\"}", 1), PersonalItem("list", "b", "", 5)))
        assertEquals(Personal().copy(games = mapOf("g" to OwnGame())), p)
        assertFalse(Personal.valid(PersonalItem("otra", "a", "{}", 1)))
        assertFalse(Personal.valid(PersonalItem("list", "a", "no", 1)))
    }

    @Test fun gana_lo_mas_reciente() {
        val mine = PersonalItem("list", "a", "{}", 50)
        assertTrue(replaces(mine, mine.copy(data = "", at = 60), 100))
        assertFalse(replaces(mine, mine.copy(data = "", at = 40), 100))
        assertFalse(replaces(mine, mine.copy(at = 60), 100))
        assertTrue(replaces(mine.copy(at = 900), mine.copy(data = "", at = 60), 100)) // Un reloj adelantado no gana siempre.
        assertFalse(replaces(null, mine.copy(data = ""), 100))
    }

    @Test fun temas_compartidos() {
        val look = Look(Tone.BLACK, "azul", 7, Backdrop.COVER, corners = Corners.ROUND, glass = Glass.CLEAR, pace = Pace.FAST)
        val code = Shared.write("Noche ñ", look)
        assertEquals("Noche ñ" to look, Shared.read("mira: $code !"))
        // Creado por la versión de Windows.
        assertEquals("Mar" to look.copy(tone = Tone.LIGHT), Shared.read("LP1.eyJuIjoiTWFyIiwidCI6ImxpZ2h0IiwiYyI6ImF6dWwiLCJoIjo3LCJiIjoiY292ZXIiLCJlIjoicm91bmQiLCJnIjoiY2xlYXIiLCJ2IjoiZmFzdCJ9"))
        for (bad in listOf("", null, "LP1.", "LP1.abcdefghijk", "LP1." + "A".repeat(3000), "hola")) assertNull(Shared.read(bad))
    }

    @Test fun bloques_de_inicio() {
        assertEquals(HomeLayout.default.map { it to true }, HomeLayout.of(emptyList(), emptyList()))
        val b = HomeLayout.of(listOf("nuevos", "-semana", "lista:a", "lista:borrada", "x", "nuevos", ""), listOf("a", "b"))
        assertEquals(HomeLayout.default.size + 2, b.size)
        assertEquals("nuevos" to true, b[0])
        assertTrue("semana" to false in b && "lista:b" to false in b && "lista:a" to true in b)
        assertEquals(b, HomeLayout.of(HomeLayout.save(b), listOf("a", "b")))
    }
}
