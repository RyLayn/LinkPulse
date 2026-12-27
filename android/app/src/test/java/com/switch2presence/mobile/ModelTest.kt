package com.switch2presence.mobile

import java.time.LocalDate
import java.time.ZoneId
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

    @Test fun `el resumen reparte el tiempo por días y por juego`() {
        val zone = java.time.ZoneOffset.UTC; val today = LocalDate.of(2026, 12, 24)
        fun s(game: String, ago: Long, minutes: Long) = today.minusDays(ago).atStartOfDay().plusHours(23).toEpochSecond(zone).let { Session("$game$ago$minutes", g(game), it, it + minutes * 60, minutes * 60) }
        val h = summarize(listOf(s("a", 0, 30), s("a", 0, 15), s("b", 6, 60), s("a", 7, 500), s("b", -1, 5)), today, zone)
        assertEquals(listOf(500L, 0, 0, 0, 0, 0, 45), h.days.map { it / 60 }) // 60 y los 440 minutos que siguieron tras medianoche.
        assertEquals(listOf("a" to 545L, "b" to 65L), h.top.map { it.game.title to it.seconds / 60 })
        assertEquals(Triple(610L, 5, 2), Triple(h.total / 60, h.count, h.games))
        assertEquals(7, summarize(emptyList(), today, zone).days.size)
    }

    @Test fun `entre dos fichas gana la más reciente que diga algo distinto`() {
        val mine = Card(g("a"), CardState.PLAYING, 4, "x", 1_000)
        assertTrue(replaces(mine, mine.copy(rating = 5, at = 2_000))); assertFalse(replaces(mine, mine.copy(rating = 5, at = 900))); assertFalse(replaces(mine, mine.copy(at = 2_000)))
        assertTrue(replaces(mine, Card(g("a"), at = 2_000))) // Vaciada en el PC.
        assertFalse(replaces(null, Card(g("a"), at = 5))); assertTrue(replaces(null, mine))
        assertTrue(replaces(mine.copy(at = 9_000), mine.copy(rating = 5, at = 2_000), now = 3_000)) // La de aquí la fechó un reloj adelantado.
        assertEquals("Jugando  ★★★★☆", mine.line)
        assertEquals(mine, Card.fromJson(mine.toJson(3_000), 3_000))
        assertEquals(Card(g("a"), CardState.NONE, 5, "", 100), Card.fromJson(g("a").toJson().put("status", 40).put("rating", 9).put("ago", -5), 100))
    }

    @Test fun `la racha cuenta los días seguidos hasta hoy o ayer`() {
        val zone = java.time.ZoneOffset.UTC; val today = LocalDate.of(2026, 12, 26)
        fun s(ago: Long, hour: Int = 12, hours: Long = 1) = today.minusDays(ago).atTime(hour, 0).toEpochSecond(zone).let { Session("$ago$hour", g("a"), it, it + hours * 3600, hours * 3600) }
        assertEquals(0, streak(emptyList(), today, zone))
        assertEquals(3, streak(listOf(s(0), s(1), s(2), s(4)), today, zone))
        assertEquals(2, streak(listOf(s(1), s(2)), today, zone)); assertEquals(0, streak(listOf(s(2)), today, zone))
        assertEquals(2, streak(listOf(s(1, 22, 5)), today, zone)); assertEquals(1, streak(listOf(s(1, 23, 1)), today, zone)) // Pasa de medianoche; acaba justo en ella.
    }

    @Test fun `una partida olvidada se reconoce y el límite se puede quitar`() {
        val h = 3_600_000L
        assertTrue(forgotten(4 * h, 0, 4)); assertFalse(forgotten(4 * h - 1, 0, 4))
        assertFalse(forgotten(6 * h, 3 * h, 4)); assertFalse(forgotten(900 * h, 0, 0))
    }

    @Test fun `reconoce una versión nueva`() {
        for (yes in listOf("v1.8.1", "1.10.0", "2.0.0")) assertTrue(yes, isNewer(yes, "1.8.0"))
        for (no in listOf("1.8.0", "v1.6.1", "beta", "", null, "1.9")) assertFalse(isNewer(no, "1.8.0"))
    }

    @Test fun `las partidas de un PC antiguo, sin identificador, no comparten clave ni se pueden borrar`() {
        val old = List(3) { Session("", g("A"), 100, 100, 60) }
        assertEquals(3, old.mapIndexed { i, s -> s.key(i) }.toSet().size)
        assertFalse(old[0].removable)
        val known = listOf(old[0].copy(pcId = 7), old[0].copy(uid = "x"))
        assertEquals(listOf<Any>(7L, "x"), known.mapIndexed { i, s -> s.key(i) })
        assertTrue(known.all { it.removable })
    }

    @Test fun `el detalle reúne modo, jugadores, mensaje y código de amigo`() {
        fun text(d: Detail, code: String = "") = Lines.of(Profile.all[0], Game("n:1", "Zelda", 2, null), d, 0, code).second
        assertEquals("Modo portátil", text(Detail()))
        assertEquals("Modo dock", text(Detail(docked = true)))
        assertEquals("Modo portátil", text(Detail(ConsoleMode.Handheld, docked = true)))
        assertEquals("", text(Detail(ConsoleMode.Hidden)))
        assertEquals("Modo dock, 2 jugadores, Rey final, SW-1", text(Detail(ConsoleMode.Dock, 2, "Rey final"), "SW-1"))
        assertEquals(Detail(ConsoleMode.Dock, 1, "a b"), Detail(ConsoleMode.Dock, 0, "  a \n b ").clean())
        assertEquals(60, Detail(note = "x".repeat(90)).clean().note.length)
        for (ok in listOf("SW-1234-5678-9012", "123456789012", "sw 1234 5678 9012")) assertEquals("SW-1234-5678-9012", friendCode(ok))
        assertEquals("", friendCode(" - "))
        for (no in listOf("1234", "XX-1234-5678-9012", "hola")) assertEquals(null, friendCode(no))
    }

    @Test fun `una partida que pasa de medianoche se reparte entre los días`() {
        val zone = ZoneId.of("America/Lima"); val today = LocalDate.of(2026, 12, 26)
        val start = today.minusDays(2).atTime(9, 0).atZone(zone).toEpochSecond()
        val g = g("Zelda")
        val d = summarize(listOf(Session("a", g, start, start + 47 * 3600, 47 * 3600L), Session("", g, start, start, 0)), today, zone).days
        assertEquals(listOf(0L, 0L, 0L, 0L, 15 * 3600L, 24 * 3600L, 8 * 3600L), d)
        // Con pausas, el tiempo jugado se reparte en proporción.
        assertEquals(1800L, summarize(listOf(Session("b", g, today.atStartOfDay(zone).toEpochSecond() - 3600, today.atStartOfDay(zone).toEpochSecond() + 3600, 3600)), today, zone).days.last())
    }

    @Test fun `el tiempo se lee de un vistazo`() {
        assertEquals(listOf("30 s", "45 min", "1 h", "1,5 h", "2 h", "26 h"), listOf(30L, 2700, 3590, 5400, 7200, 93600).map(::brief))
        assertEquals("2 h", duration(7_200))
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

    @Test fun `los recientes incluyen lo jugado en el PC`() {
        fun s(id: String, at: Long) = Session(id + at, g(id), at, at + 60, 60)
        assertEquals(listOf("A", "C", "B"), recents(listOf("A", "B"), listOf(s("C", 300), s("B", 200), s("C", 100))))
        assertEquals(listOf("C"), recents(emptyList(), listOf(s("C", 300))))
    }

    @Test fun `todos los textos tienen traducción y conserva sus datos`() {
        val texts = org.json.JSONObject(java.io.File("src/main/assets/en.json").readText()).let { o -> o.keys().asSequence().associateWith { o.getString(it) } }
        val code = java.io.File("src/main/java").walk().filter { it.extension == "kt" }.joinToString("\n") { it.readText() }
        val used = Regex("""\btr\("((?:[^"\\]|\\.)*)"""").findAll(code).map { it.groupValues[1].replace("\\n", "\n").replace("\\\"", "\"") }.toSet()
        assertTrue(used.size > 200)
        assertEquals(emptyList<String>(), used.filter { it !in texts })
        val holes = Regex("""\{\d}""")
        for ((es, en) in texts) assertEquals(es, holes.findAll(es).map { it.value }.sorted().toList(), holes.findAll(en).map { it.value }.sorted().toList())
    }

    @Test fun los_dias_de_un_juego_suman_lo_mismo_que_su_total() {
        val zone = ZoneId.of("Europe/Madrid"); val day = LocalDate.of(2026, 3, 10); val g = Game("n:1", "Mario", 2, null)
        fun s(back: Long, hour: Int, minutes: Long, played: Long): Session { val at = day.minusDays(back).atTime(hour, 0).atZone(zone).toEpochSecond(); return Session("u$back$hour", g, at, at + minutes * 60, played * 60) }
        val all = listOf(s(0, 23, 120, 61), s(0, 10, 30, 30), s(3, 8, 0, 0), s(9, 20, 3000, 3000))
        val days = playDays(all, zone)
        assertEquals(all.sumOf { it.seconds }, days.sumOf { it.seconds })
        assertEquals(listOf(-1L, 0, 3, 7, 8, 9).map { day.minusDays(it) }, days.map { it.day })
        assertEquals(2, days[1].sessions); assertEquals(30 * 60 + 61 * 30L, days[1].seconds)
        assertEquals(day.atTime(10, 0).atZone(zone).toEpochSecond(), days[1].from)
        assertEquals(0L, days[2].seconds); assertEquals(24 * 3600L, days[4].seconds)
        assertEquals(1, playDays(listOf(s(0, 22, 120, 120)), zone).size) // Acaba justo a medianoche.
        // La noche del cambio de hora dura una hora menos.
        assertEquals(listOf(3600L, 4 * 3600L), playDays(listOf(Session("x", g, LocalDate.of(2026, 3, 28).atTime(23, 0).atZone(zone).toEpochSecond(), 0, 5 * 3600)), zone).map { it.seconds }.reversed())
        assertTrue(playDays(emptyList(), zone).isEmpty())
    }

    @Test fun la_descarga_completa_aguanta_cortes_y_no_repite_lo_guardado() = kotlinx.coroutines.runBlocking {
        val asked = java.util.concurrent.atomic.AtomicInteger(); val seen = java.util.concurrent.ConcurrentHashMap<Int, Int>(); val ok = java.util.concurrent.ConcurrentHashMap<Int, Int>()
        var waited = false; var last = 0
        val saved = getAll((0 until 400).toList(), 6, 2, { false }, { d, w -> waited = waited || w; synchronized(seen) { last = maxOf(last, d) } }) { i ->
            val n = asked.incrementAndGet(); val times = seen.merge(i, 1, Int::plus)!!
            when {
                n in 100..160 -> Got.OFFLINE
                i == 9 -> Got.GONE
                i == 11 -> Got.AGAIN // Siempre falla: se abandona tras varios intentos.
                i % 10 == 3 && times == 1 -> Got.AGAIN
                else -> { ok.merge(i, 1, Int::plus); Got.SAVED }
            }
        }
        assertEquals(398, saved); assertEquals(400, last); assertTrue(waited)
        assertTrue(ok.values.all { it == 1 })
        // Sin Wi-Fi no se pide nada hasta que vuelve.
        val checks = java.util.concurrent.atomic.AtomicInteger(); val before = asked.get()
        assertEquals(3, getAll(listOf(1, 2, 3), 2, 1, { checks.incrementAndGet() < 5 }, { _, _ -> }) { asked.incrementAndGet(); Got.SAVED })
        assertEquals(before + 3, asked.get())
        // Con Internet pero con un servidor bloqueado, guarda las demás y termina en vez de insistir para siempre.
        val part = kotlinx.coroutines.withTimeout(20_000) { getAll((0 until 100).toList(), 6, 2, { false }, { _, _ -> }, { true }) { if (it % 3 == 0) Got.OFFLINE else Got.SAVED } }
        assertEquals(66, part)
    }
}
