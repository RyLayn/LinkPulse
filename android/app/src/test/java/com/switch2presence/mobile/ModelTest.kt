package com.switch2presence.mobile

import org.junit.Assert.*
import org.junit.Test

class ModelTest {
    private fun g(t: String) = Game(t, t, 2, null)

    @Test fun `busca sin acentos ni símbolos y por relevancia`() {
        val all = listOf(g("Super Mario Odyssey"), g("Pokémon™ Escarlata"), g("Mario Kart World"), g("Mario Kart 8 Deluxe"))
        assertEquals("Pokémon™ Escarlata", search(all, "pokemon esc").single().title)
        assertEquals(listOf("Mario Kart World", "Mario Kart 8 Deluxe", "Super Mario Odyssey"), search(all, "MARIO").map { it.title })
        assertEquals("Mario Kart World", search(all, "world kart").single().title)
        assertEquals(4, search(all, "  ").size)
    }

    @Test fun `solo admite portadas públicas`() {
        assertNull(coverProblem("https://www.nintendo.com/a.jpg"))
        assertNull(coverProblem(""))
        for (bad in listOf("http://a.com/x.jpg", "https://192.168.1.4/x.jpg", "https://localhost/x", "C:\\foto.png", "https://a.com/" + "x".repeat(300))) assertNotNull(bad, coverProblem(bad))
    }

    @Test fun `reconoce las direcciones de la red local`() {
        for (ok in listOf("192.168.0.2", "10.1.1.1", "172.16.0.1", "172.31.9.9")) assertTrue(ok, isPrivateAddress(ok))
        for (no in listOf("8.8.8.8", "172.32.0.1", "192.169.0.1", "malo.com", "192.168.1", "192.168.1.999")) assertFalse(no, isPrivateAddress(no))
    }

    @Test fun `ajusta los textos a los límites de Discord`() {
        assertEquals("Hola", fit(" Hola "))
        assertTrue(fit("X").length >= 2)
        val long = fit("ñ".repeat(100) + "🎮".repeat(30))
        assertTrue(long.toByteArray().size <= 128 && long.endsWith("…") && '\uFFFD' !in long)
    }

    @Test fun `el tiempo descuenta las pausas`() {
        val p = Playing(Source.PHONE, Status.PLAYING, g("a"), 1_000, 0)
        assertEquals(4_000, p.elapsedNow(5_000))
        assertEquals(4_000, p.copy(status = Status.PAUSED, elapsed = 4_000).elapsedNow(99_000))
        assertEquals("01:01:01", clock(3_661_000))
        assertEquals("1 h 5 min", duration(3_900))
    }

    @Test fun `cambiar la hora del móvil no estropea la sesión`() {
        val s = Session("u", g("a"), 1_000, 400, -600).sane()
        assertEquals(1_000L to 0L, s.end to s.seconds)
        assertEquals(50, Session("u", g("a"), 100, 150, 9_999).sane().seconds)
        val good = Session("u", g("a"), 100, 200, 60)
        assertEquals(good, good.sane())
    }

    @Test fun `el nombre del móvil no repite la marca`() {
        assertEquals("Google Pixel 9", deviceName("Google", "Pixel 9"))
        assertEquals("Samsung SM-S926B", deviceName("samsung", "SM-S926B"))
        assertEquals("Xiaomi 14", deviceName("Xiaomi", "xiaomi 14"))
    }

    @Test fun `el catálogo preparado al compilar tiene las mismas claves que calcula la app y viene ordenado`() {
        val games = java.io.File("src/main/assets/catalogo.txt").readLines().map(::parseEntry)
        assertTrue(games.size > 20000)
        for (g in games) assertEquals(g.title, normalize(g.title), g.searchKey)
        assertEquals(games.map { it.searchKey }.sorted(), games.map { it.searchKey })
        assertEquals("Mario Kart World", search(games, "mario kart world").first().title)
        assertTrue(games.all { it.cover == null || it.cover.startsWith("https://") } && games.all { it.platform in 1..2 } && games.distinctBy { it.id }.size == games.size)
    }

    @Test fun `un juego nuevo entra en su sitio`() {
        val list = listOf(g("Animal"), g("Mario"), g("Zelda"))
        for (t in listOf("Aaa", "Kirby", "Mario", "Zzz")) assertEquals((list + g(t)).map { it.searchKey }.sorted(), withGame(list, g(t)).map { it.searchKey })
        assertEquals(1, withGame(emptyList(), g("A")).size)
        assertEquals(listOf("Zelda", "Animal"), pick(list, listOf("Zelda", "no existe", "Animal")).map { it.title })
    }
}
