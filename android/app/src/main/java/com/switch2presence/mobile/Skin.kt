package com.switch2presence.mobile

import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

enum class Tone(private val es: String) { SYSTEM("Sistema"), LIGHT("Claro"), DARK("Oscuro"), BLACK("Negro");
    val label get() = tr(es)
}
enum class Backdrop(private val es: String) { PLAIN("Liso"), GRADIENT("Degradado"), COVER("Portada del juego");
    val label get() = tr(es)
}
enum class CoverScale(private val es: String, val dp: Int) { SMALL("Pequeñas", 84), MEDIUM("Medianas", 104), LARGE("Grandes", 150);
    val label get() = tr(es)
}

/** Color RGB como 0xRRGGBB. Sin tipos de Android para poder probarlo en el PC. */
@JvmInline value class Rgb(val v: Int) {
    val r get() = v shr 16 and 255
    val g get() = v shr 8 and 255
    val b get() = v and 255

    fun mix(o: Rgb, t: Double) = of(r + (o.r - r) * t, g + (o.g - g) * t, b + (o.b - b) * t)

    /** Contraste según WCAG, entre 1 y 21. */
    fun contrast(o: Rgb): Double { val a = luminance(); val c = o.luminance(); return (max(a, c) + 0.05) / (min(a, c) + 0.05) }

    private fun luminance(): Double {
        fun channel(c: Int): Double { val x = c / 255.0; return if (x <= 0.04045) x / 12.92 else ((x + 0.055) / 1.055).pow(2.4) }
        return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b)
    }

    /** Tono, saturación y brillo. */
    fun hsv(): Triple<Double, Double, Double> {
        val x = r / 255.0; val y = g / 255.0; val z = b / 255.0
        val top = max(x, max(y, z)); val d = top - min(x, min(y, z))
        val h = if (d == 0.0) 0.0 else when (top) { x -> (y - z) / d % 6; y -> (z - x) / d + 2; else -> (x - y) / d + 4 }
        return Triple((h * 60 + 360) % 360, if (top == 0.0) 0.0 else d / top, top)
    }

    companion object {
        fun of(r: Double, g: Double, b: Double) = Rgb((r.roundToInt() shl 16) or (g.roundToInt() shl 8) or b.roundToInt())
        fun hsv(h: Double, s: Double, v: Double): Rgb {
            fun f(n: Int): Double { val k = (n + h / 60) % 6; return v - v * s * max(0.0, min(min(k, 4 - k), 1.0)) }
            return of(f(5) * 255, f(3) * 255, f(1) * 255)
        }
    }
}

/** Color principal y secundario de un tema. Misma lista que en el PC (Palette.cs); los nombres son propios, sin marcas. */
data class Swatch(val id: String, private val es: String, val fromGames: Boolean, val main: Rgb, val second: Rgb) {
    val name get() = tr(es)
    companion object {
        const val OF_GAME = "juego"
        const val CUSTOM = "propio"

        val all = listOf(
            Swatch("rojo", "Rojo", false, Rgb(0xE60012), Rgb(0xFF7A45)), Swatch("linkpulse", "LinkPulse", false, Rgb(0x00D5F2), Rgb(0xFF2D55)),
            Swatch("azul", "Azul", false, Rgb(0x2F7BFF), Rgb(0x22C7E8)), Swatch("morado", "Morado", false, Rgb(0x8A4DFF), Rgb(0xE64DD2)),
            Swatch("verde", "Verde", false, Rgb(0x22A861), Rgb(0xA6D94A)), Swatch("naranja", "Naranja", false, Rgb(0xF27A1A), Rgb(0xF5C518)),
            Swatch("rosa", "Rosa", false, Rgb(0xEC4C8E), Rgb(0xFF9E7A)), Swatch("grafito", "Grafito", false, Rgb(0x7A8294), Rgb(0xB4BAC8)),
            Swatch("fontanero", "Fontanero", true, Rgb(0xE52521), Rgb(0x2B6FE3)), Swatch("heroe", "Héroe del bosque", true, Rgb(0x2E9E5B), Rgb(0xD9B44A)),
            Swatch("tinta", "Guerra de tinta", true, Rgb(0xC6E01C), Rgb(0x7A3FF2)), Swatch("estelar", "Cazadora estelar", true, Rgb(0xF2681B), Rgb(0x17A7A0)),
            Swatch("bolarosa", "Bola rosa", true, Rgb(0xF277A8), Rgb(0xF9C74F)), Swatch("isla", "Isla tranquila", true, Rgb(0x35B79C), Rgb(0xF2D28B)),
            Swatch("rayo", "Entrenador eléctrico", true, Rgb(0xF5C518), Rgb(0x3B4CCA)), Swatch("jungla", "Jungla dorada", true, Rgb(0xD08A2E), Rgb(0x4E9A41)),
            Swatch("arcoiris", "Pista arcoíris", true, Rgb(0xE23BA8), Rgb(0x2FB8F0))
        )

        fun find(id: String) = all.firstOrNull { it.id == id } ?: all[0]
        fun fromHue(hue: Int) = Swatch(CUSTOM, "A tu gusto", false, Rgb.hsv(hue.toDouble(), 0.78, 0.92), Rgb.hsv((hue + 40) % 360.0, 0.7, 0.95))

        /** Color más vivo de una portada ya reducida, o null si es gris. */
        fun fromPixels(pixels: IntArray): Swatch? {
            val bins = 24
            val weight = DoubleArray(bins); val r = DoubleArray(bins); val g = DoubleArray(bins); val b = DoubleArray(bins)
            for (p in pixels) {
                val c = Rgb(p and 0xFFFFFF)
                val (h, s, v) = c.hsv()
                if (s < 0.28 || v < 0.22) continue
                val i = (h / 360 * bins).toInt() % bins; val w = s * v
                weight[i] += w; r[i] += c.r * w; g[i] += c.g * w; b[i] += c.b * w
            }
            fun best(allowed: (Int) -> Boolean) = (0 until bins).filter { weight[it] > 0 && allowed(it) }.maxByOrNull { weight[it] }
            fun vivid(i: Int): Rgb {
                val (h, s, v) = Rgb.of(r[i] / weight[i], g[i] / weight[i], b[i] / weight[i]).hsv()
                return Rgb.hsv(h, s.coerceIn(0.55, 0.88), v.coerceIn(0.6, 0.92))
            }
            val first = best { true } ?: return null
            val second = best { abs(it - first).let { d -> min(d, bins - d) } >= 3 } // Debe distinguirse del primero.
            val main = vivid(first)
            return Swatch(OF_GAME, "Color del juego", false, main, second?.let(::vivid) ?: main.mix(WHITE, 0.35))
        }
    }
}

private val WHITE = Rgb(0xFFFFFF)
private val INK = Rgb(0x101114)

/** Colores de la interfaz, calculados para que los textos sean legibles con cualquier tema. Mismo cálculo que en el PC. */
data class Palette(
    val light: Boolean, val bg: Rgb, val surface: Rgb, val raised: Rgb, val line: Rgb, val text: Rgb, val muted: Rgb, val accent: Rgb, val onAccent: Rgb,
    val accentText: Rgb, val accentSoft: Rgb, val second: Rgb, val good: Rgb, val warn: Rgb, val bad: Rgb
) {
    companion object {
        fun create(tone: Tone, swatch: Swatch): Palette {
            val light = tone == Tone.LIGHT; val black = tone == Tone.BLACK; val a = swatch.main
            val bg = if (light) Rgb(0xF4F5F9).mix(a, 0.04) else if (black) Rgb(0) else Rgb(0x14151A).mix(a, 0.045)
            val surface = if (light) WHITE.mix(a, 0.01) else if (black) Rgb(0x0F1014).mix(a, 0.03) else Rgb(0x1C1E26).mix(a, 0.05)
            val raised = if (light) Rgb(0xE8EAF1).mix(a, 0.07) else Rgb(if (black) 0x1C1E25 else 0x272A36).mix(a, 0.06)
            val toward = if (light) INK else WHITE
            fun readable(c: Rgb) = reach(c, toward) { x -> x.contrast(bg) >= 4.5 && x.contrast(surface) >= 4.5 && x.contrast(raised) >= 4.5 }
            fun pick(day: Int, night: Int) = Rgb(if (light) day else night)
            // Texto blanco sobre el color salvo que sea muy claro (amarillos, verdes lima).
            val white = WHITE.contrast(a) >= 3.6
            val accent = if (white) reach(a, INK) { WHITE.contrast(it) >= 4.5 } else reach(a, WHITE) { INK.contrast(it) >= 4.5 }
            return Palette(light, bg, surface, raised, if (light) Rgb(0xD5D8E2) else Rgb(if (black) 0x22252E else 0x2E3240), pick(0x15171E, 0xF2F3F5), readable(pick(0x565B6B, 0xA9AEBD)),
                accent, if (white) WHITE else INK, readable(a), surface.mix(a, if (light) 0.14 else 0.2), swatch.second,
                readable(pick(0x12803C, 0x3BD16F)), readable(pick(0x8F5B00, 0xF5B83D)), readable(pick(0xC2182B, 0xFF6B70)))
        }

        private inline fun reach(from: Rgb, toward: Rgb, ok: (Rgb) -> Boolean): Rgb {
            var t = 0.0
            while (t < 1) { val c = from.mix(toward, t); if (ok(c)) return c; t += 0.04 }
            return toward
        }
    }
}

/** Redondeo de las esquinas. */
enum class Corners(private val es: String) { STRAIGHT("Rectas"), SOFT("Suaves"), ROUND("Redondas");
    val label get() = tr(es)
    fun of(radius: Float) = when (this) { STRAIGHT -> 2f; SOFT -> radius; ROUND -> radius * 1.7f }
}
/** Cuánto se ve el fondo a través de los paneles. */
enum class Glass(private val es: String, val alpha: Float) { SOLID("Sólidos", 1f), SOFT("Translúcidos", 0.72f), CLEAR("Cristal", 0.45f);
    val label get() = tr(es)
}
/** Ritmo de las animaciones. */
enum class Pace(private val es: String, val scale: Float) { CALM("Tranquilo", 1.6f), NORMAL("Normal", 1f), FAST("Rápido", 0.6f);
    val label get() = tr(es)
}
enum class TextSize(private val es: String, val scale: Float) { SMALL("Pequeño", 0.9f), NORMAL("Normal", 1f), LARGE("Grande", 1.12f), HUGE("Muy grande", 1.25f);
    val label get() = tr(es)
}
/** Cómo se ve la lista de juegos. */
enum class LibraryView(private val es: String) { GRID("Cuadrícula"), LIST("Lista compacta"), COVERS("Portadas grandes");
    val label get() = tr(es)
}

internal inline fun <reified T : Enum<T>> named(name: String?, other: T) = enumValues<T>().firstOrNull { it.name.equals(name, true) } ?: other

data class Look(val tone: Tone = Tone.DARK, val color: String = "rojo", val hue: Int = 210, val backdrop: Backdrop = Backdrop.GRADIENT, val covers: CoverScale = CoverScale.MEDIUM, val motion: Boolean = true,
    val corners: Corners = Corners.SOFT, val glass: Glass = Glass.SOLID, val pace: Pace = Pace.NORMAL, val text: TextSize = TextSize.NORMAL, val view: LibraryView = LibraryView.GRID) {
    /** Lo que viaja en un tema. El tamaño de letra y el de las portadas no: dependen de la vista y de la pantalla de cada uno. */
    fun theme(name: String, order: Long = 0): org.json.JSONObject = org.json.JSONObject().put("n", name).put("t", tone.name.lowercase()).put("c", color).put("h", hue).put("b", backdrop.name.lowercase())
        .put("e", corners.name.lowercase()).put("g", glass.name.lowercase()).put("v", pace.name.lowercase()).apply { if (order > 0) put("o", order) }
    /** Este aspecto con los colores y las formas de [t]. */
    fun with(t: Look) = copy(tone = t.tone, color = t.color, hue = t.hue, backdrop = t.backdrop, corners = t.corners, glass = t.glass, pace = t.pace)
    companion object {
        /** Lo que falte o no se reconozca queda como de serie: un tema de una versión más nueva también vale. */
        fun read(o: org.json.JSONObject): Pair<String, Look>? {
            val name = Personal.name(o.text("n")).ifEmpty { return null }
            val color = o.text("c")?.takeIf { c -> c == Swatch.OF_GAME || c == Swatch.CUSTOM || Swatch.all.any { it.id == c } } ?: Swatch.all[0].id
            return name to Look(named(o.text("t"), Tone.DARK), color, o.optInt("h", 210).coerceIn(0, 359), named(o.text("b"), Backdrop.GRADIENT), corners = named(o.text("e"), Corners.SOFT), glass = named(o.text("g"), Glass.SOLID), pace = named(o.text("v"), Pace.NORMAL))
        }
    }

    fun swatch(ofGame: Swatch?) = when (color) { Swatch.OF_GAME -> ofGame ?: Swatch.all[0]; Swatch.CUSTOM -> Swatch.fromHue(hue); else -> Swatch.find(color) }
}

/** Media de cada píxel con sus vecinos. Son mil píxeles y se hace una vez por juego. */
fun soften(from: IntArray, w: Int, h: Int) = IntArray(from.size) { at ->
    val x = at % w; val y = at / w
    var r = 0; var g = 0; var b = 0; var n = 0
    for (j in max(0, y - 2)..min(h - 1, y + 2)) for (i in max(0, x - 2)..min(w - 1, x + 2)) { val c = Rgb(from[j * w + i] and 0xFFFFFF); r += c.r; g += c.g; b += c.b; n++ }
    (0xFF shl 24) or (r / n shl 16) or (g / n shl 8) or (b / n)
}
