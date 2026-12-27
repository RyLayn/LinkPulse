package com.switch2presence.mobile

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.listSaver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.res.ResourcesCompat
import androidx.core.graphics.drawable.toBitmap
import androidx.lifecycle.compose.collectAsStateWithLifecycle

val GameList.tint get() = Swatch.find(color).main.color()

private val drawn = HashMap<String, ImageVector>()
/** Cada trazo se interpreta una sola vez. */
private fun glyph(id: String): ImageVector {
    val key = if (id in Glyph.all) id else Glyph.FALLBACK
    return drawn.getOrPut(key) { ImageVector.Builder(key, 24.dp, 24.dp, 24f, 24f).addPath(PathParser().parsePathString(Glyph.all.getValue(key)).toNodes(), fill = SolidColor(Color.Black)).build() }
}
@Composable
fun GlyphIcon(id: String, tint: Color = LocalContentColor.current, size: Dp = 18.dp) = Icon(glyph(id), null, Modifier.size(size), tint)

private fun copy(context: Context, text: String) = runCatching { context.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("LinkPulse", text)) }.isSuccess

/** Aparece con un fundido corto cada vez que cambia [key]. */
@Composable
fun Modifier.fresh(key: Any): Modifier {
    val t = remember { Animatable(1f) }
    val seen = remember { mutableStateOf(key) }
    if (LocalSkin.current.motion) LaunchedEffect(key) { if (seen.value != key) { seen.value = key; t.snapTo(0f); t.animateTo(1f, tween(260)) } }
    return graphicsLayer { alpha = t.value }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun Sheet(title: String, close: () -> Unit, content: @Composable ColumnScope.() -> Unit) = ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
    Column(Modifier.fillMaxWidth().imePadding().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), Arrangement.spacedBy(12.dp)) { Title(title); content() }
}

@Composable
private fun Label(text: String) = Text(text, fontSize = 14.sp, fontWeight = FontWeight.Medium)

/** Botón pequeño de la barra de la lista. */
@Composable
fun Tool(icon: Int, name: String, on: Boolean, click: () -> Unit) = Box(Modifier.size(40.dp).clip(round(12.dp)).background(if (on) LocalSkin.current.accent else Color.Transparent).press(name, click).semantics { contentDescription = name }, Alignment.Center) {
    Icon(painterResource(icon), null, Modifier.size(21.dp), if (on) LocalSkin.current.onAccent else MaterialTheme.colorScheme.onSurfaceVariant)
}

// Juegos

@Composable
fun GameLine(g: Game, liked: Boolean, today: String, open: () -> Unit) = Row(Modifier.fillMaxWidth().press(onClick = open).padding(vertical = 4.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
    Cover(g, Modifier.size(52.dp))
    Column(Modifier.weight(1f)) {
        Text(g.title, fontSize = 15.sp, lineHeight = 20.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
        Text(if (g.upcoming(today)) tr("Sale el {0}", day(g.released!!)) else g.platformName, color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = 12.sp, lineHeight = 16.sp, maxLines = 1)
    }
    if (liked) Icon(painterResource(R.drawable.ic_star), tr("Favorito"), Modifier.size(18.dp), LocalSkin.current.warn)
}

private val Shade = Brush.verticalGradient(0.5f to Color.Transparent, 1f to Color(0xD9000000))

/** Solo la portada, grande, con el nombre encima. */
@Composable
fun GameArt(g: Game, liked: Boolean, open: () -> Unit) = Box(Modifier.press(onClick = open).fillMaxWidth().aspectRatio(1f).clip(round(14.dp))) {
    Cover(g, Modifier.fillMaxSize())
    Box(Modifier.fillMaxSize().background(Shade))
    Text(g.title, Modifier.align(Alignment.BottomStart).padding(12.dp), Color.White, fontSize = 14.sp, lineHeight = 18.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
    if (liked) Icon(painterResource(R.drawable.ic_star), tr("Favorito"), Modifier.align(Alignment.TopEnd).padding(8.dp).background(Color(0xCC14151A), round(8.dp)).padding(5.dp).size(16.dp), Color(0xFFF5B83D))
}

/** Para que girar el móvil no quite los filtros. */
val FilterSaver = listSaver<GameFilter, Any?>({ listOf(it.id, it.name, it.platform, it.state?.ordinal, it.stars, it.list, it.favorites, it.order) },
    { v -> GameFilter(v[0] as String, v[1] as String, v[2] as Int, (v[3] as Int?)?.let { CardState.entries[it] }, v[4] as Int, v[5] as String?, v[6] as Boolean, v[7] as Long) })

/** Condiciones que se aplican al momento. [base]: filtro de siempre elegido, que también entra al guardar. */
@Composable
fun FilterSheet(hub: Hub, personal: Personal, f: GameFilter, saved: GameFilter?, inList: Boolean, base: Int, set: (GameFilter) -> Unit, made: (GameFilter) -> Unit, close: () -> Unit) = Sheet(tr("Filtros"), close) {
    var naming by rememberSaveable { mutableStateOf(false) }
    var sure by remember { mutableStateOf(false) }
    Options(tr("Consola"), listOf(tr("Cualquiera") to 0, "Switch 2" to 2, "Switch" to 1), f.platform) { set(f.copy(platform = it)) }
    Options(tr("Estado"), listOf<Pair<String, CardState?>>(tr("Cualquiera") to null) + CardState.entries.map { it.label to it }, f.state) { set(f.copy(state = it)) }
    Options(tr("Puntuación"), listOf(tr("Cualquiera") to 0) + (1..5).map { (if (it == 5) "★★★★★" else tr("{0} o más", "★".repeat(it))) to it }, f.stars) { set(f.copy(stars = it)) }
    if (!inList && personal.lists.isNotEmpty()) Options(tr("Lista"), listOf<Pair<String, String?>>(tr("Cualquiera") to null) + personal.lists.map { it.name to it.id }, f.list) { set(f.copy(list = it)) }
    Toggle(tr("Solo favoritos"), f.favorites) { set(f.copy(favorites = it)) }
    if (saved != null) {
        MainButton({ hub.save(f.copy(id = saved.id, name = saved.name, order = saved.order)); close() }, Modifier.fillMaxWidth(), f.conditions > 0 && !f.sameAs(saved)) { Text(tr("Guardar cambios")) }
        TextButton({ sure = true }, Modifier.fillMaxWidth()) { Text(tr("Eliminar filtro"), color = MaterialTheme.colorScheme.error) }
        if (sure) Confirm(tr("¿Eliminar el filtro «{0}»?", saved.name), tr("Los juegos no cambian."), tr("Eliminar"), { sure = false }) { hub.remove(saved); close() }
    } else if (!inList) MainButton({ naming = true }, Modifier.fillMaxWidth(), f.conditions > 0) { Text(tr("Guardar filtro…")) }
    LineButton({ set(GameFilter()) }, Modifier.fillMaxWidth(), f.conditions > 0) { Text(tr("Quitar filtros")) }
    if (naming) NameDialog(tr("Guardar filtro"), { naming = false }) { name ->
        val new = f.copy(id = Personal.newId(), name = name, order = System.currentTimeMillis(), favorites = f.favorites || base == 3, platform = if (f.platform != 0) f.platform else if (base == 1) 2 else if (base == 2) 1 else 0)
        hub.save(new); made(new); close()
    }
}

@Composable
private fun NameDialog(title: String, close: () -> Unit, accept: (String) -> Unit) {
    var name by rememberSaveable { mutableStateOf("") }
    val ok = { if (name.isNotBlank()) { close(); accept(Personal.name(name)) } }
    AlertDialog(close, confirmButton = { TextButton(ok, enabled = name.isNotBlank()) { Text(tr("Guardar")) } }, dismissButton = { TextButton(close) { Text(tr("Cancelar"), color = MaterialTheme.colorScheme.onSurface) } }, title = { Text(title) },
        text = { OutlinedTextField(name, { name = it.take(Personal.MAX_NAME) }, Modifier.fillMaxWidth(), label = { Text(tr("Nombre")) }, singleLine = true, keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done), keyboardActions = KeyboardActions(onDone = { ok() })) })
}

// Listas

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun GlyphPicker(chosen: String, set: (String) -> Unit) {
    Label(tr("Icono"))
    FlowRow(Modifier.selectableGroup(), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Glyph.all.keys.forEach { id ->
            val on = id == chosen; val name = tr(Glyph.names.getValue(id))
            Box(Modifier.size(48.dp).clip(round(12.dp)).background(if (on) LocalSkin.current.accent else MaterialTheme.colorScheme.surfaceContainerHigh).selectable(on, role = Role.RadioButton) { set(id) }.semantics { contentDescription = name }, Alignment.Center) {
                GlyphIcon(id, if (on) LocalSkin.current.onAccent else MaterialTheme.colorScheme.onSurfaceVariant, 24.dp)
            }
        }
    }
}

/** Crea una lista o cambia la que se le pase. */
@Composable
fun ListSheet(hub: Hub, list: GameList?, saved: (GameList) -> Unit, close: () -> Unit) = Sheet(if (list == null) tr("Nueva lista") else tr("Cambiar lista"), close) {
    var name by rememberSaveable { mutableStateOf(list?.name.orEmpty()) }
    var icon by rememberSaveable { mutableStateOf(list?.icon ?: "estrella") }
    var color by rememberSaveable { mutableStateOf(list?.color ?: "azul") }
    var sure by remember { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    OutlinedTextField(name, { name = it.take(Personal.MAX_NAME) }, Modifier.fillMaxWidth(), label = { Text(tr("Nombre")) }, singleLine = true, supportingText = { Text(tr("Por ejemplo: Con mi hermano, o Para el viaje.")) },
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done), keyboardActions = KeyboardActions(onDone = { focus.clearFocus() }))
    GlyphPicker(icon) { icon = it }
    Swatches(tr("Color"), Swatch.all, color) { color = it }
    MainButton({
        val new = GameList(list?.id ?: Personal.newId(), Personal.name(name), icon, color, list?.order ?: System.currentTimeMillis())
        hub.save(new); saved(new); close()
    }, Modifier.fillMaxWidth(), name.isNotBlank()) { Text(tr("Guardar")) }
    if (list != null) {
        TextButton({ sure = true }, Modifier.fillMaxWidth()) { Text(tr("Eliminar lista"), color = MaterialTheme.colorScheme.error) }
        if (sure) Confirm(tr("¿Eliminar la lista «{0}»?", list.name), tr("Los juegos siguen en tu lista general, con su historial y su ficha."), tr("Eliminar"), { sure = false }) { hub.remove(list); close() }
    }
}

/** La ficha de siempre y, en otra pestaña, las listas y lo que se publica de este juego. */
@Composable
fun CardTabs(hub: Hub, g: Game) {
    var own by rememberSaveable(g.id) { mutableStateOf(false) }
    val motion = LocalSkin.current.motion
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Chip(!own, { own = false }, { Text(tr("Mi ficha")) }, line = true); Chip(own, { own = true }, { Text(tr("Listas y Discord")) }, line = true) }
    AnimatedContent(own, transitionSpec = { if (motion) (fadeIn(tween(220, 60)) + slideInHorizontally(tween(260)) { (if (targetState) 1 else -1) * it / 10 }) togetherWith fadeOut(tween(90)) else still }, label = "ficha") { if (it) OwnEditor(hub, g) else CardEditor(hub, g) }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun OwnEditor(hub: Hub, g: Game) = Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val own = personal.own(g.id)
    val latest by rememberUpdatedState(own)
    var making by rememberSaveable { mutableStateOf(false) }
    Text(tr("Tus listas"), fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        personal.lists.forEach { l ->
            val on = l.id in own.lists
            Chip(on, { hub.save(g.id, own.copy(lists = if (on) own.lists - l.id else own.lists + l.id)) }, { Text(l.name) }, line = true, icon = { GlyphIcon(l.icon, if (on) LocalSkin.current.onAccent else l.tint) })
        }
        TextButton({ making = true }) { Text(tr("Nueva lista…")) }
    }
    if (making) ListSheet(hub, null, { hub.save(g.id, latest.copy(lists = latest.lists + it.id)) }) { making = false }
    Text(tr("En Discord, solo con este juego"), fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
    Note(tr("Se aplica solo cada vez que lo publiques. Los demás juegos no cambian."))
    Options(tr("Perfil"), listOf<Pair<String, String?>>(tr("El de siempre") to null) + personal.profiles.map { it.shown to it.id }, own.profile?.takeIf { id -> personal.profiles.any { it.id == id } }) { hub.save(g.id, own.copy(profile = it)) }
    Options(tr("Modo de la consola"), listOf<Pair<String, ConsoleMode?>>(tr("El de siempre") to null) + ConsoleMode.entries.map { it.label to it }, own.mode) { hub.save(g.id, own.copy(mode = it)) }
    var note by rememberSaveable(g.id) { mutableStateOf(own.note) }
    var typed by remember { mutableStateOf(false) }
    fun keep() { if (typed) { typed = false; hub.save(g.id, latest.copy(note = Detail(note = note).clean().note)) } }
    LaunchedEffect(own.note) { if (!typed && note.trim() != own.note) note = own.note } // Pudo cambiar en el PC.
    LaunchedEffect(note) { kotlinx.coroutines.delay(1200); keep() }
    DisposableEffect(Unit) { onDispose { keep() } }
    OutlinedTextField(note, { note = it.take(60); typed = true }, Modifier.fillMaxWidth(), label = { Text(tr("Mensaje (opcional)")) }, singleLine = true)
}

// Perfiles

/** Un toque cambia de perfil. */
@Composable
fun ProfileChips(personal: Personal, game: String, use: (Profile) -> Unit) = Column(Modifier.fillMaxWidth(), Arrangement.spacedBy(2.dp)) {
    val current = personal.profileOf(game)
    LazyRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally)) {
        items(personal.profiles, key = { it.id }) { p -> Chip(p.id == current.id, { use(p) }, { Text(p.shown) }, icon = { GlyphIcon(p.icon) }) }
    }
    if (personal.own(game).profile != null) Note(tr("Este juego tiene su propio perfil: lo que elijas aquí solo cambia este juego."))
}

@Composable
fun ProfilesPanel(hub: Hub) = Panel(tr("Perfiles")) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val now by hub.shown.collectAsStateWithLifecycle()
    var editing by rememberSaveable { mutableStateOf<String?>(null) }
    Note(tr("Cada perfil dice qué cuentas de tu partida y con qué palabras. Cambia de uno a otro con un toque, aquí o en Inicio."))
    val game = now?.game ?: sample
    Column(Modifier.selectableGroup()) {
        personal.profiles.forEach { p ->
            val lines = hub.linesOf(p, game, now?.detail ?: Detail())
            Row(verticalAlignment = Alignment.CenterVertically) {
                Row(Modifier.weight(1f).heightIn(min = 60.dp).selectable(p.id == personal.profile.id, role = Role.RadioButton) { hub.use(p) }.padding(vertical = 6.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                    RadioButton(p.id == personal.profile.id, null)
                    GlyphIcon(p.icon, MaterialTheme.colorScheme.primary, 22.dp)
                    Column(Modifier.weight(1f)) { Text(p.shown, fontWeight = FontWeight.Medium); Note(listOf(lines.first, lines.second).filter { it.isNotEmpty() }.joinToString("\n").ifEmpty { tr("Solo el nombre del juego") }) }
                }
                IconButton({ editing = p.id }) { Icon(painterResource(R.drawable.ic_edit), tr("Cambiar el perfil ") + p.shown, tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            }
        }
    }
    LineButton({ editing = "" }, Modifier.fillMaxWidth()) { Text(tr("Nuevo perfil…")) }
    editing?.let { id -> ProfileSheet(hub, personal.profiles.firstOrNull { it.id == id }) { editing = null } }
}

private val sample get() = Game("", tr("Nombre del juego"), 2, null)

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ProfileSheet(hub: Hub, profile: Profile?, close: () -> Unit) = Sheet(profile?.let { tr("Perfil «{0}»", it.shown) } ?: tr("Nuevo perfil"), close) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val now by hub.shown.collectAsStateWithLifecycle()
    val base = profile ?: Profile("", "", "estrella", "{consola}, {modo}", "{jugadores}, {mensaje}")
    fun shown(t: String) = Lines.named(tr(t), Lang.english)
    fun stored(t: String, original: String) = if (t.trim() == shown(original)) original else t // Sin tocar, el texto de serie sigue al idioma.
    var name by rememberSaveable { mutableStateOf(base.name) }
    var icon by rememberSaveable { mutableStateOf(base.icon) }
    var first by rememberSaveable(stateSaver = TextFieldValue.Saver) { mutableStateOf(TextFieldValue(shown(base.first))) }
    var second by rememberSaveable(stateSaver = TextFieldValue.Saver) { mutableStateOf(TextFieldValue(shown(base.second))) }
    var time by rememberSaveable { mutableStateOf(base.time) }
    var link by rememberSaveable { mutableStateOf(base.link) }
    var onSecond by rememberSaveable { mutableStateOf(false) }
    var sure by remember { mutableStateOf(false) }
    if (profile?.builtIn != true) {
        OutlinedTextField(name, { name = it.take(Personal.MAX_NAME) }, Modifier.fillMaxWidth(), label = { Text(tr("Nombre")) }, singleLine = true)
        GlyphPicker(icon) { icon = it }
    }
    OutlinedTextField(first, { if (it.text.length <= Lines.MAX) first = it }, Modifier.fillMaxWidth().onFocusChanged { if (it.isFocused) onSecond = false }, label = { Text(tr("Primera línea")) }, maxLines = 3)
    OutlinedTextField(second, { if (it.text.length <= Lines.MAX) second = it }, Modifier.fillMaxWidth().onFocusChanged { if (it.isFocused) onSecond = true }, label = { Text(tr("Segunda línea")) }, maxLines = 3)
    Note(tr("Añade piezas: LinkPulse las cambia por el dato de cada partida. Las que no tengan nada que decir no se ven."))
    /** Entra donde está el cursor, separada de lo que haya delante. */
    fun add(v: TextFieldValue, piece: String): TextFieldValue {
        val before = v.text.take(v.selection.min).trimEnd(); val after = v.text.drop(v.selection.max)
        val text = before + (if (before.isEmpty()) "" else if (before.last() in ",;:·•|/-–—([") " " else ", ") + "{" + piece + "}"
        return if (text.length + after.length > Lines.MAX) v else TextFieldValue(text + after, TextRange(text.length))
    }
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Lines.pieces.zip(listOf("Juego", "Consola", "Modo", "Jugadores", "Mensaje", "Horas jugadas", "Código de amigo")).forEach { (piece, label) ->
            val key = if (Lang.english) piece.second else piece.first
            Chip(false, { if (onSecond) second = add(second, key) else first = add(first, key) }, { Text("+ " + tr(label)) }, line = true)
        }
    }
    Label(tr("Así se verá"))
    val game = now?.game ?: sample
    val lines = hub.linesOf(Profile("", "", icon, stored(first.text, base.first), stored(second.text, base.second)), game, now?.detail ?: Detail(ConsoleMode.Auto, 2, tr("Rey final")))
    Surface(Modifier.fillMaxWidth(), round(14.dp), MaterialTheme.colorScheme.surfaceContainerHigh) {
        Row(Modifier.padding(12.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
            Cover(game, Modifier.size(72.dp))
            Column(Modifier.weight(1f)) {
                Text(game.title, color = MaterialTheme.colorScheme.onSurface, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis)
                listOf(lines.first, lines.second).filter { it.isNotEmpty() }.forEach { Note(it) }
                if (time) Note("00:42:00", LocalSkin.current.good)
            }
        }
    }
    if (first.text.contains(CODE) || second.text.contains(CODE)) if (personal.friend.published.isEmpty()) Note(tr("Tu código de amigo no se ve porque no lo has activado en «Código de amigo»."))
    Toggle(tr("Mostrar el tiempo que llevas jugando"), time) { time = it }
    Toggle(tr("Botón para que tus amigos descarguen LinkPulse"), link) { link = it }
    MainButton({
        val new = base.copy(id = profile?.id ?: Personal.newId(), name = if (profile?.builtIn == true) base.name else Personal.name(name), icon = icon, first = stored(first.text, base.first), second = stored(second.text, base.second), time = time, link = link)
        hub.save(new)
        if (profile == null) hub.use(new)
        close()
    }, Modifier.fillMaxWidth(), profile?.builtIn == true || name.isNotBlank()) { Text(tr("Guardar")) }
    if (profile != null) {
        if (profile.builtIn) { if (profile != Profile.all.first { it.id == profile.id }) TextButton({ hub.remove(profile); close() }, Modifier.fillMaxWidth()) { Text(tr("Volver al original")) } }
        else TextButton({ sure = true }, Modifier.fillMaxWidth()) { Text(tr("Eliminar perfil"), color = MaterialTheme.colorScheme.error) }
        if (sure) Confirm(tr("¿Eliminar el perfil «{0}»?", profile.name), tr("Lo que lo usaba volverá al perfil «Completo»."), tr("Eliminar"), { sure = false }) { hub.remove(profile); close() }
    }
}
private val CODE = Regex("\\{\\s*(c[oó]digo|code)\\s*\\}", RegexOption.IGNORE_CASE)

// Código de amigo

@Composable
fun CodeCard(hub: Hub, modifier: Modifier) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val friend = personal.friend
    if (friend.code.isEmpty()) return
    Panel(tr("Tu código de amigo"), modifier) {
        CodeRow(friend.code)
        Toggle(tr("Mostrar en Discord"), friend.show) { hub.save(friend.copy(show = it)) }
    }
}

@Composable
private fun CodeRow(code: String) {
    val context = LocalContext.current
    var copied by remember(code) { mutableStateOf(false) }
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(code, Modifier.weight(1f), fontSize = 20.sp, fontWeight = FontWeight.Bold)
        FilledTonalButton({ copied = copy(context, code) }, shape = buttonShape) { Icon(painterResource(R.drawable.ic_copy), null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text(if (copied) tr("Copiado") else tr("Copiar")) }
    }
}

@Composable
fun FriendPanel(hub: Hub) = Panel(tr("Código de amigo")) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val friend = personal.friend
    val latest by rememberUpdatedState(friend)
    var code by rememberSaveable { mutableStateOf(friend.code) }
    var typing by remember { mutableStateOf(false) }
    val focus = LocalFocusManager.current
    val valid = friendCode(code)
    LaunchedEffect(friend.code) { if (!typing) code = friend.code } // Pudo cambiar en el PC.
    val finish by rememberUpdatedState { if (valid != null) { code = valid; hub.save(Friend(valid, valid.isNotEmpty() && latest.show)) } }
    DisposableEffect(Unit) { onDispose { if (typing) finish() } } // Cambiar de pestaña también es terminar de escribir.
    OutlinedTextField(code, { code = it.take(24) }, Modifier.fillMaxWidth().onFocusChanged { if (typing && !it.isFocused) finish(); typing = it.isFocused }, label = { Text(tr("Código de amigo de Nintendo")) }, singleLine = true, isError = valid == null && !typing,
        supportingText = { Text(if (valid == null && !typing) tr("No se ha guardado: son doce cifras, como SW-1234-5678-9012.") else tr("Lo encuentras en la consola, en tu página de usuario. Se guarda en tus equipos.")) },
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done), keyboardActions = KeyboardActions(onDone = { focus.clearFocus() }))
    if (friend.code.isNotEmpty()) {
        CodeRow(friend.code)
        Toggle(tr("Mostrar en Discord"), friend.show) { hub.save(friend.copy(show = it)) }
    }
    Note(tr("Lo verá cualquiera que pueda ver tu actividad. Sale en los perfiles que lleven la pieza «Código de amigo»."))
}

// Inicio

@Composable
fun HomeSheet(hub: Hub, close: () -> Unit) = Sheet(tr("Personalizar Inicio"), close) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val saved by hub.home.collectAsStateWithLifecycle()
    val blocks = HomeLayout.of(saved, personal.lists.map { it.id })
    fun set(b: List<Pair<String, Boolean>>) = hub.setHome(HomeLayout.save(b))
    val motion = LocalSkin.current.motion
    Note(tr("Elige qué se ve debajo de tu partida y en qué orden. También puedes poner tus listas."))
    // Dentro de una hoja que ya se desplaza hace falta una altura fija; con letra grande, más alta.
    val tall = 56.dp * (LocalDensity.current.fontScale / 1.2f).coerceAtLeast(1f)
    LazyColumn(Modifier.fillMaxWidth().height((tall + 6.dp) * blocks.size), verticalArrangement = Arrangement.spacedBy(6.dp), userScrollEnabled = false) {
        itemsIndexed(blocks, key = { _, b -> b.first }) { i, (id, on) ->
            val name = when (id) {
                HomeLayout.WEEK -> tr("Tu semana"); HomeLayout.CODE -> tr("Tu código de amigo"); HomeLayout.RECENT -> tr("Recientes"); HomeLayout.LIKED -> tr("Favoritos"); HomeLayout.PENDING -> tr("Pendientes de jugar")
                HomeLayout.NEW -> tr("Recién salidos en Switch 2"); HomeLayout.SOON -> tr("Próximamente en Switch 2"); else -> tr("Lista: ") + personal.lists.firstOrNull { HomeLayout.LIST + it.id == id }?.name.orEmpty()
            }
            Surface((if (motion) Modifier.animateItem() else Modifier).fillMaxWidth().height(tall), round(12.dp), MaterialTheme.colorScheme.surfaceContainerHigh) {
                Row(Modifier.padding(start = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Row(Modifier.weight(1f).fillMaxHeight().toggleable(on, role = Role.Checkbox) { v -> set(blocks.map { if (it.first == id) id to v else it }) }, Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
                        Checkbox(on, null, Modifier.padding(start = 8.dp)); Text(name, color = MaterialTheme.colorScheme.onSurface, maxLines = 2, fontSize = 15.sp, lineHeight = 19.sp, overflow = TextOverflow.Ellipsis)
                    }
                    fun swap(o: Int) = set(blocks.toMutableList().apply { add(o, removeAt(i)) })
                    IconButton({ swap(i - 1) }, enabled = i > 0) { Icon(painterResource(R.drawable.ic_up), tr("Subir") + " " + name) }
                    IconButton({ swap(i + 1) }, enabled = i < blocks.lastIndex) { Icon(painterResource(R.drawable.ic_down), tr("Bajar") + " " + name) }
                }
            }
        }
    }
    MainButton(close, Modifier.fillMaxWidth()) { Text(tr("Listo")) }
    TextButton({ hub.setHome(emptyList()) }, Modifier.fillMaxWidth(), enabled = saved.isNotEmpty()) { Text(tr("Como venía")) }
}

// Temas e icono

@Composable
fun ThemesPanel(hub: Hub, look: Look) = Panel(tr("Mis temas")) {
    val personal by hub.personal.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var naming by rememberSaveable { mutableStateOf(false) }
    var importing by rememberSaveable { mutableStateOf(false) }
    var gone by remember { mutableStateOf<SavedLook?>(null) }
    Note(tr("Guarda el aspecto de ahora para volver a él cuando quieras, o compártelo con un código."))
    personal.looks.forEach { t ->
        val swatch = t.look.swatch(null)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Row(Modifier.weight(1f).heightIn(min = 48.dp).press(tr("Usar este tema")) { hub.setLook(look.with(t.look)) }, Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                Box(Modifier.size(26.dp).background(Brush.linearGradient(listOf(swatch.main.color(), swatch.second.color())), CircleShape))
                Text(t.name, Modifier.weight(1f), fontWeight = if (look.with(t.look) == look) FontWeight.Bold else FontWeight.Normal, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            IconButton({ runCatching { context.startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, Shared.write(t.name, t.look)), null)) } }) { Icon(painterResource(R.drawable.ic_share), tr("Compartir ") + t.name, tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            IconButton({ gone = t }) { Icon(painterResource(R.drawable.ic_delete), tr("Eliminar ") + t.name, tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
    }
    LineButton({ naming = true }, Modifier.fillMaxWidth()) { Text(tr("Guardar este tema…")) }
    LineButton({ importing = true }, Modifier.fillMaxWidth()) { Text(tr("Importar…")) }
    if (naming) NameDialog(tr("Guardar este tema"), { naming = false }) { hub.save(SavedLook(Personal.newId(), it, look, System.currentTimeMillis())) }
    gone?.let { t -> Confirm(tr("¿Eliminar el tema «{0}»?", t.name), tr("El aspecto de ahora no cambia."), tr("Eliminar"), { gone = null }) { hub.remove(t) } }
    if (importing) ImportDialog({ importing = false }) { (name, l) -> hub.save(SavedLook(Personal.newId(), name, l, System.currentTimeMillis())); hub.setLook(look.with(l)) }
}

@Composable
private fun ImportDialog(close: () -> Unit, accept: (Pair<String, Look>) -> Unit) {
    val context = LocalContext.current
    var text by rememberSaveable { mutableStateOf("") }
    val found = remember(text) { Shared.read(text) }
    val open = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        // Un tema ocupa menos de un kilobyte: de un archivo equivocado solo se lee el principio.
        if (uri != null) text = runCatching { context.contentResolver.openInputStream(uri)!!.reader().use { r -> val b = CharArray(4000); String(b, 0, r.read(b).coerceAtLeast(0)) } }.getOrDefault("").trim().ifEmpty { "?" }
    }
    AlertDialog(close, confirmButton = { TextButton({ found?.let { close(); accept(it) } }, enabled = found != null) { Text(tr("Importar")) } }, dismissButton = { TextButton(close) { Text(tr("Cancelar"), color = MaterialTheme.colorScheme.onSurface) } }, title = { Text(tr("Importar un tema")) }, text = {
        Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(10.dp)) {
            OutlinedTextField(text, { text = it.take(4000) }, Modifier.fillMaxWidth(), label = { Text(tr("Pega aquí el código")) }, maxLines = 4, isError = text.isNotBlank() && found == null,
                supportingText = { Text(if (found != null) tr("Tema «{0}». Se guardará con los tuyos y se aplicará.", found.first) else if (text.isBlank()) tr("Empieza por «LP1.».") else tr("Aquí no hay ningún tema de LinkPulse.")) })
            LineButton({ runCatching { open.launch("*/*") } }, Modifier.fillMaxWidth()) { Text(tr("Abrir un archivo…")) }
        }
    })
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun IconPanel(hub: Hub) = Panel(tr("Icono de la app")) {
    val resources = LocalResources.current
    var chosen by remember { mutableStateOf(hub.store.icon) }
    FlowRow(Modifier.selectableGroup(), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        AppIcon.entries.forEach { i ->
            val image = remember(i, resources) { ResourcesCompat.getDrawable(resources, i.image, null)!!.toBitmap(168, 168).asImageBitmap() }
            val ring by animateFloatAsState(if (i == chosen) 1f else 0f, if (LocalSkin.current.motion) tween(220) else snap(), label = "icono")
            Column(Modifier.width(88.dp).selectable(i == chosen, role = Role.RadioButton) { chosen = i; hub.store.icon = i }.padding(6.dp), Arrangement.spacedBy(4.dp), Alignment.CenterHorizontally) {
                Box(Modifier.size(68.dp).border(2.5.dp, LocalSkin.current.accent.copy(alpha = ring), CircleShape).padding(6.dp)) { Image(image, null, Modifier.fillMaxSize().clip(CircleShape)) }
                Text(i.label, fontSize = 13.sp, maxLines = 1, softWrap = false, overflow = TextOverflow.Visible)
            }
        }
    }
    Note(tr("Cambia al salir de la app. Si tenías LinkPulse en la pantalla de inicio, puede que tengas que ponerlo otra vez."))
}
