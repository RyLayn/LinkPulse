package com.switch2presence.mobile

import android.app.Activity
import android.graphics.Bitmap
import androidx.compose.animation.*
import androidx.compose.animation.core.*
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.LocalIndication
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import coil3.SingletonImageLoader
import coil3.request.ImageRequest
import coil3.request.allowHardware
import coil3.toBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

/** Ritmo y esquinas elegidos. Los fija el tema antes de dibujar nada, y al cambiar se vuelve a dibujar todo. */
private var pace = Pace.NORMAL
private var corners = Corners.SOFT
fun <T> tween(millis: Int = 300, delay: Int = 0, easing: Easing = FastOutSlowInEasing): TweenSpec<T> = TweenSpec((millis * pace.scale).toInt(), (delay * pace.scale).toInt(), easing)
fun round(size: Dp): RoundedCornerShape = RoundedCornerShape(corners.of(size.value).dp)
/** Los botones de Material son redondos salvo que se pidan esquinas rectas. */
val buttonShape: Shape get() = if (corners == Corners.STRAIGHT) round(0.dp) else CircleShape

fun Rgb.color(alpha: Float = 1f) = Color(0xFF000000.toInt() or v).copy(alpha = alpha)

/** Colores que no existen en Material y si se permiten animaciones (Android las apaga también si el usuario las quitó del sistema). */
class Skin(val palette: Palette, val look: Look) {
    val motion get() = look.motion
    val covers get() = look.covers
    val good = palette.good.color()
    val warn = palette.warn.color()
    val accent = palette.accent.color()
    val onAccent = palette.onAccent.color()
}

/** Portada actual desenfocada, para teñir la tarjeta de la partida. */
val LocalArt = staticCompositionLocalOf<ImageBitmap?> { null }
val LocalSkin = staticCompositionLocalOf<Skin> { error("Falta el tema") }

/** La portada actual reducida: da el color del tema y, ampliada, un fondo desenfocado sin ningún filtro costoso. */
class CoverTint(val image: ImageBitmap, val swatch: Swatch?)

@Composable
fun LinkPulseTheme(hub: Hub, content: @Composable () -> Unit) {
    val look by hub.look.collectAsStateWithLifecycle()
    val now by hub.shown.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var tint by remember { mutableStateOf<CoverTint?>(null) }
    val game = now?.game
    LaunchedEffect(game?.id) {
        tint = if (game == null) null else listOfNotNull(withContext(Dispatchers.IO) { hub.covers.find(game) }, game.cover, game.alt).firstNotNullOfOrNull { url ->
            val request = ImageRequest.Builder(context).data(url).size(32).allowHardware(false).build()
            SingletonImageLoader.get(context).execute(request).image?.let { image -> withContext(Dispatchers.Default) { read(image.toBitmap()) } }
        }
    }
    val tone = if (look.tone != Tone.SYSTEM) look.tone else if (isSystemInDarkTheme()) Tone.DARK else Tone.LIGHT
    val swatch = look.swatch(tint?.swatch)
    val skin = remember(tone, swatch, look) { Skin(Palette.create(tone, swatch), look) }
    pace = look.pace; corners = look.corners
    val view = LocalView.current
    SideEffect {
        (context as? Activity)?.window?.let { w -> WindowCompat.getInsetsController(w, view).run { isAppearanceLightStatusBars = skin.palette.light; isAppearanceLightNavigationBars = skin.palette.light } }
    }
    CompositionLocalProvider(LocalSkin provides skin, LocalArt provides tint?.image) {
        MaterialTheme(remember(skin) { scheme(skin.palette, look.glass.alpha) }, remember(look.corners) { if (look.corners == Corners.SOFT) Shapes() else Shapes(round(4.dp), round(8.dp), round(12.dp), round(16.dp), round(24.dp)) }, Type) {
            CompositionLocalProvider(LocalContentColor provides skin.palette.text.color()) {
                Box(if (look.backdrop == Backdrop.PLAIN) Modifier.fillMaxSize().background(skin.palette.bg.color()) else Modifier.fillMaxSize()) {
                    BackdropLayer(look.backdrop, skin, tint?.image)
                    content()
                }
            }
        }
    }
}

@Composable
private fun BoxScope.BackdropLayer(style: Backdrop, skin: Skin, cover: ImageBitmap?) {
    if (style == Backdrop.PLAIN) return
    val a = skin.palette.accent; val b = skin.palette.second
    // Se pinta una vez en una imagen pequeña: en cada fotograma solo hay que ampliarla.
    Box(Modifier.matchParentSize().drawWithCache {
        val w = (size.width / 12).toInt().coerceAtLeast(1); val h = (size.height / 12).toInt().coerceAtLeast(1)
        val image = ImageBitmap(w, h)
        val small = Size(w.toFloat(), h.toFloat())
        Canvas(image).run {
            fun fill(paint: Paint) = drawRect(0f, 0f, small.width, small.height, paint)
            fun glow(c: Rgb, alpha: Float, center: Offset, radius: Float) = fill(Paint().apply { shader = RadialGradientShader(center, small.maxDimension * radius, listOf(c.color(alpha), c.color(0f))) })
            fill(Paint().apply { color = skin.palette.bg.color() })
            glow(a, if (skin.palette.light) 0.13f else 0.2f, Offset(small.width * 0.9f, 0f), 0.6f)
            glow(b, if (skin.palette.light) 0.1f else 0.13f, Offset(0f, small.height), 0.55f)
        }
        onDrawBehind { drawImage(image, dstSize = IntSize(size.width.toInt() + 1, size.height.toInt() + 1), filterQuality = FilterQuality.Low) }
    })
    if (style == Backdrop.COVER) AnimatedContent(cover, Modifier.matchParentSize(), { if (skin.motion) fadeIn(tween(600)) togetherWith fadeOut(tween(600)) else still }, label = "fondo") {
        if (it != null) Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, alpha = if (skin.palette.light) 0.16f else 0.24f, filterQuality = FilterQuality.Medium)
    }
}

private fun read(b: Bitmap): CoverTint {
    val w = b.width; val h = b.height
    var data = IntArray(w * h).also { b.getPixels(it, 0, w, 0, 0, w, h) }
    val swatch = Swatch.fromPixels(data)
    repeat(3) { data = soften(data, w, h) }
    return CoverTint(Bitmap.createBitmap(data, w, h, Bitmap.Config.ARGB_8888).asImageBitmap(), swatch)
}

/** [Palette.accentText] hace de color principal porque Material lo usa sobre todo en textos y bordes; los botones usan [MainButton]. */
private fun scheme(p: Palette, glass: Float): ColorScheme {
    val text = p.text.color(); val muted = p.muted.color(); val raised = p.raised.color(); val surface = p.surface.color(); val soft = p.accentSoft.color()
    return (if (p.light) lightColorScheme() else darkColorScheme()).copy(
        primary = p.accentText.color(), onPrimary = p.bg.color(), primaryContainer = soft, onPrimaryContainer = text, secondary = p.accentText.color(), onSecondary = p.bg.color(),
        secondaryContainer = soft, onSecondaryContainer = text, background = p.bg.color(), onBackground = text, surface = p.bg.color(), onSurface = text, surfaceVariant = raised, onSurfaceVariant = muted,
        surfaceTint = Color.Transparent, surfaceContainerLowest = p.bg.color(), surfaceContainerLow = surface, surfaceContainer = surface.copy(alpha = glass), surfaceContainerHigh = raised, surfaceContainerHighest = raised,
        inverseSurface = text, inverseOnSurface = p.bg.color(), outline = muted, outlineVariant = p.line.color(), error = p.bad.color(), onError = p.bg.color()
    )
}

val still = EnterTransition.None togetherWith ExitTransition.None

@Composable
fun MainButton(onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, content: @Composable RowScope.() -> Unit) {
    val skin = LocalSkin.current
    Button(onClick, modifier, enabled, buttonShape, colors = ButtonDefaults.buttonColors(skin.accent, skin.onAccent), content = content)
}

/** Pulsable que se hunde un poco bajo el dedo. */
@Composable
fun Modifier.press(label: String? = null, onClick: () -> Unit): Modifier {
    val source = remember { MutableInteractionSource() }
    val pressed by source.collectIsPressedAsState()
    val scale = animateFloatAsState(if (pressed && LocalSkin.current.motion) 0.94f else 1f, spring(Spring.DampingRatioMediumBouncy, Spring.StiffnessMediumLow), label = "pulsar")
    return graphicsLayer { scaleX = scale.value; scaleY = scale.value }.clickable(source, LocalIndication.current, onClickLabel = label, role = Role.Button, onClick = onClick)
}

/** Los bloques de una pantalla entran uno tras otro, desde abajo, la primera vez que se ven. */
@Composable
fun Modifier.enter(order: Int): Modifier {
    if (!LocalSkin.current.motion) return this
    val shown = androidx.compose.runtime.saveable.rememberSaveable { mutableStateOf(false) }
    val t = remember { Animatable(if (shown.value) 1f else 0f) }
    LaunchedEffect(Unit) { t.animateTo(1f, tween(380, 55 * order, FastOutSlowInEasing)); shown.value = true }
    return graphicsLayer { alpha = t.value; translationY = (1 - t.value) * 28.dp.toPx() }
}

/** Punto de estado con un latido breve cada tres segundos: entre latidos no se dibuja nada. */
@Composable
fun BeatDot(color: Color, beating: Boolean) {
    val beat = remember { Animatable(1f) }
    if (beating && LocalSkin.current.motion) LaunchedEffect(Unit) { while (true) { beat.snapTo(0f); beat.animateTo(1f, tween(900, easing = LinearOutSlowInEasing)); delay(2100) } }
    Box(Modifier.size(10.dp).drawBehind {
        val t = beat.value
        if (t < 1f) drawCircle(color.copy(alpha = 0.6f * (1 - t)), size.minDimension / 2 * (1 + 1.4f * t))
    }.background(color, CircleShape))
}

/** Aparte para que cada segundo se redibuje solo el reloj. En pausa, o con la pantalla apagada, no hace nada. */
@Composable
fun Elapsed(p: Playing) {
    var tick by remember(p) { mutableLongStateOf(System.currentTimeMillis()) }
    val owner = LocalLifecycleOwner.current
    if (p.status == Status.PLAYING) LaunchedEffect(p, owner) {
        owner.repeatOnLifecycle(Lifecycle.State.STARTED) { while (true) { tick = System.currentTimeMillis(); delay(1000 - tick.minus(p.since).mod(1000L)) } }
    }
    val text = clock(p.elapsedNow(tick))
    val motion = LocalSkin.current.motion
    val style = TextStyle(fontSize = 36.sp, fontWeight = FontWeight.Bold, fontFeatureSettings = "tnum")
    Row(Modifier.clearAndSetSemantics { contentDescription = tr("Tiempo: {0}", text) }, verticalAlignment = Alignment.CenterVertically) {
        text.forEachIndexed { i, digit ->
            key(text.length - i) {
                if (!motion || digit == ':') Text(digit.toString(), style = style)
                else AnimatedContent(digit, transitionSpec = { (slideInVertically(tween(220)) { it / 2 } + fadeIn(tween(220)) togetherWith slideOutVertically(tween(220)) { -it / 2 } + fadeOut(tween(160))).using(null) }, label = "cifra") { Text(it.toString(), style = style) }
            }
        }
    }
}

/** Los títulos de los diálogos, con el mismo peso que los de las tarjetas. */
private val Type = Typography().run { copy(headlineSmall = headlineSmall.copy(fontSize = 20.sp, lineHeight = 26.sp, fontWeight = FontWeight.SemiBold)) }
