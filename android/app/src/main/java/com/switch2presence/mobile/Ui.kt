package com.switch2presence.mobile

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.animation.*
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import coil3.compose.AsyncImage
import coil3.request.ImageRequest
import coil3.request.crossfade
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.text.DateFormat
import java.time.LocalDate
import java.util.Date

private enum class Tab(val label: String, val icon: Int) {
    HOME("Inicio", R.drawable.ic_home), GAMES("Juegos", R.drawable.ic_games), HISTORY("Historial", R.drawable.ic_history), SETTINGS("Ajustes", R.drawable.ic_tune)
}

/** Con la letra del sistema muy grande, el nombre completo importa más que su tamaño. */
@Composable
private fun TabLabel(t: Tab) = Text(t.label, fontSize = (12 * minOf(1f, 1.15f / LocalDensity.current.fontScale)).sp, maxLines = 1, softWrap = false)

private enum class Section(val label: String, val note: String, val icon: Int) {
    LOOK("Apariencia", "Tema, colores, fondo y animaciones", R.drawable.ic_palette), PC("Tu PC", "Usa el móvil como mando a distancia", R.drawable.ic_computer),
    DISCORD("Discord", "Quién lo muestra y qué se ve", R.drawable.ic_chat), CATALOG("Juegos", "Catálogo y novedades", R.drawable.ic_games), ABOUT("Acerca de", "Versión y autor", R.drawable.ic_info)
}

/** Reparto de la pantalla. [wide]: barra lateral en lugar de inferior. [low]: poca altura, como un móvil apaisado. */
private class Room(val width: Dp, val height: Dp) {
    val low = height < 480.dp
    val wide = width >= 600.dp || (low && width > height)
}

@Composable
fun MainScreen(hub: Hub, askNotifications: () -> Unit) = LinkPulseTheme(hub) {
    val motion = LocalSkin.current.motion
    val saved = rememberSaveableStateHolder()
    var tab by rememberSaveable { mutableStateOf(Tab.HOME) }
    var section by rememberSaveable { mutableStateOf<Section?>(null) }
    val snack = remember { SnackbarHostState() }
    val message by hub.message.collectAsStateWithLifecycle()
    val pairing by hub.pairing.collectAsStateWithLifecycle()
    LaunchedEffect(message) { message?.let { hub.message.value = null; hub.scope.launch { snack.showSnackbar(it, duration = SnackbarDuration.Long) } } }
    BackHandler(tab != Tab.HOME) { tab = Tab.HOME }
    val go: (Tab) -> Unit = { if (it == tab) section = null; tab = it }
    val play: (Game) -> Unit = { if (hub.usesPhone()) askNotifications(); hub.play(it); tab = Tab.HOME }
    BoxWithConstraints(Modifier.fillMaxSize()) {
        val room = Room(maxWidth, maxHeight)
        Scaffold(
            containerColor = Color.Transparent,
            contentColor = MaterialTheme.colorScheme.onBackground,
            contentWindowInsets = WindowInsets.systemBars.union(WindowInsets.displayCutout),
            snackbarHost = { SnackbarHost(snack) },
            bottomBar = { if (!room.wide) NavigationBar { Tab.entries.forEach { t -> NavigationBarItem(tab == t, { go(t) }, { Icon(painterResource(t.icon), null) }, label = { TabLabel(t) }) } } }
        ) { pad ->
            // El teclado no debe tapar los resultados de la búsqueda ni el campo que se escribe.
            Row(Modifier.padding(pad).consumeWindowInsets(pad).imePadding().fillMaxSize()) {
                if (room.wide) NavigationRail(containerColor = Color.Transparent, windowInsets = WindowInsets(0)) {
                    Column(Modifier.fillMaxHeight().verticalScroll(rememberScrollState()), Arrangement.spacedBy(if (room.low) 2.dp else 12.dp, Alignment.CenterVertically)) {
                        Tab.entries.forEach { t -> NavigationRailItem(tab == t, { go(t) }, { Icon(painterResource(t.icon), null) }, label = { TabLabel(t) }) }
                    }
                }
                AnimatedContent(tab, Modifier.weight(1f).fillMaxHeight(), {
                    val side = if (targetState > initialState) 1 else -1
                    if (motion) (slideInHorizontally(tween(260)) { side * it / 10 } + fadeIn(tween(220, 40))) togetherWith fadeOut(tween(90)) else still
                }, label = "pestaña") { t ->
                    // Cada pestaña recuerda su búsqueda y su posición al volver.
                    saved.SaveableStateProvider(t.name) {
                        Box(Modifier.fillMaxSize(), Alignment.TopCenter) {
                            when (t) {
                                Tab.HOME -> Home(hub, room, play, { tab = Tab.GAMES }, { section = Section.PC; tab = Tab.SETTINGS })
                                Tab.GAMES -> Games(hub, room, play)
                                Tab.HISTORY -> History(hub)
                                Tab.SETTINGS -> Settings(hub, room, section) { section = it }
                            }
                        }
                    }
                }
            }
        }
    }
    pairing?.let { PairDialog(it, hub::pair) { hub.pairing.value = null } }
}

@Composable
private fun Cover(game: Game, modifier: Modifier) {
    var alt by remember(game.id) { mutableStateOf(false) }
    val url = if (alt) game.alt else game.cover ?: game.alt
    val context = LocalContext.current
    val fade = LocalSkin.current.motion
    val request = remember(url, fade) { url?.let { ImageRequest.Builder(context).data(it).crossfade(if (fade) 180 else 0).build() } }
    Box(modifier.clip(RoundedCornerShape(10.dp)).background(MaterialTheme.colorScheme.surfaceVariant), Alignment.Center) {
        if (url == null) Icon(painterResource(R.drawable.ic_games), null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
        else AsyncImage(request, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, onError = { if (!alt && game.alt != null) alt = true })
    }
}

/** Con relleno propio para que se distinga sobre cualquier fondo. */
@Composable
private fun Chip(selected: Boolean, onClick: () -> Unit, label: @Composable () -> Unit) =
    FilterChip(selected, onClick, label, colors = FilterChipDefaults.filterChipColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh, labelColor = MaterialTheme.colorScheme.onSurface, selectedContainerColor = LocalSkin.current.accent, selectedLabelColor = LocalSkin.current.onAccent), border = null)

@Composable
private fun LineButton(onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, content: @Composable RowScope.() -> Unit) =
    OutlinedButton(onClick, modifier, enabled, colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.onSurface), content = content)

@Composable
private fun Title(text: String) = Text(text, fontSize = 24.sp, fontWeight = FontWeight.Bold)

@Composable
private fun Note(text: String, color: Color = MaterialTheme.colorScheme.onSurfaceVariant, modifier: Modifier = Modifier) = Text(text, modifier, color = color, fontSize = 14.sp, lineHeight = 20.sp)

@Composable
private fun Home(hub: Hub, room: Room, play: (Game) -> Unit, choose: () -> Unit, settings: () -> Unit) {
    val now by hub.shown.collectAsStateWithLifecycle()
    val games by hub.games.collectAsStateWithLifecycle()
    val recent by hub.recent.collectAsStateWithLifecycle()
    val favorites by hub.favorites.collectAsStateWithLifecycle()
    val connection by hub.pc.connection.collectAsStateWithLifecycle()
    val pcName by hub.pc.pcName.collectAsStateWithLifecycle()
    val busy by hub.busy.collectAsStateWithLifecycle()
    val direct by DiscordDirect.state.collectAsStateWithLifecycle()
    val pcDiscord by hub.pc.discord.collectAsStateWithLifecycle()
    val card = @Composable {
        if (!room.low) Title("LinkPulse")
        PcLine(connection, pcName, settings)
        val motion = LocalSkin.current.motion
        // La clave es el juego: al pausar o avanzar el tiempo no se anima la tarjeta entera.
        AnimatedContent(now, transitionSpec = {
            if (motion) (fadeIn(tween(260, 60)) + scaleIn(tween(320, 60), 0.94f)) togetherWith fadeOut(tween(120)) else still
        }, contentKey = { p -> p?.takeIf { it.status != Status.STOPPED }?.game?.id }, label = "partida") { p -> if (p == null || p.status == Status.STOPPED) {
            Surface(shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
                Column(Modifier.fillMaxWidth().padding(20.dp), Arrangement.spacedBy(12.dp)) {
                    Text("¿A qué juegas?", fontSize = 20.sp, fontWeight = FontWeight.SemiBold)
                    Note("Elige un juego y aparecerá en tu Discord.")
                    MainButton(choose, Modifier.fillMaxWidth()) { Text("Elegir juego") }
                    if (p != null) LineButton({ play(p.game) }, Modifier.fillMaxWidth(), enabled = !busy) { Text("Seguir con ${p.game.title}", maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
            }
        } else Now(hub, room, p, busy, connection, direct, pcDiscord, pcName) }
    }
    val shelves = @Composable {
        val size = if (room.width >= 840.dp && !room.low) 144.dp else 112.dp
        Strip("Recientes", remember(games, recent) { pick(games.orEmpty(), recent) }, size, play)
        Strip("Favoritos", remember(games, favorites) { if (favorites.isEmpty()) emptyList() else games.orEmpty().filter { it.id in favorites } }, size, play)
        Author()
    }
    val page = Modifier.fillMaxHeight().verticalScroll(rememberScrollState()).padding(16.dp)
    // Con anchura de sobra, la partida a un lado y los juegos al otro.
    if (room.width >= 700.dp) Row(Modifier.fillMaxSize().widthIn(max = 1200.dp)) {
        Column(page.weight(1f), Arrangement.spacedBy(16.dp)) { card() }
        Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(16.dp), Arrangement.spacedBy(16.dp)) { shelves() }
    } else Column(page.fillMaxWidth(), Arrangement.spacedBy(16.dp)) { card(); shelves() }
}

@Composable
private fun PcLine(c: PcConnection, name: String?, settings: () -> Unit) {
    val (text, color) = when (c) {
        PcConnection.UNPAIRED -> "Sin PC vinculado. Toca para vincular" to MaterialTheme.colorScheme.onSurfaceVariant
        PcConnection.SEARCHING -> "Buscando $name…" to LocalSkin.current.warn
        PcConnection.CONNECTED -> "Conectado a $name" to LocalSkin.current.good
        PcConnection.REJECTED -> "$name ya no reconoce este móvil. Vincúlalo otra vez" to MaterialTheme.colorScheme.error
    }
    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(onClick = settings), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(10.dp).background(color, RoundedCornerShape(5.dp)))
        Spacer(Modifier.width(10.dp))
        Note(text, MaterialTheme.colorScheme.onBackground)
    }
}

@Composable
private fun Now(hub: Hub, room: Room, p: Playing, busy: Boolean, c: PcConnection, direct: DiscordDirect.State, pcDiscord: String, pcName: String?) {
    val (text, good) = when {
        p.status == Status.PAUSED -> "En pausa. No se muestra en Discord" to false
        p.source == Source.PHONE -> phoneStatus(direct) to (direct == DiscordDirect.State.PUBLISHED)
        p.published -> "Visible en Discord desde $pcName" to true
        pcDiscord == "Connected" -> "Enviando a Discord…" to false
        else -> "Abre Discord en el PC para que se vea" to false
    }
    var help by remember { mutableStateOf(false) }
    if (help) NotShown { help = false }
    val name = @Composable { align: TextAlign -> Text(p.game.title, fontSize = 20.sp, lineHeight = 25.sp, fontWeight = FontWeight.SemiBold, textAlign = align, maxLines = 4, overflow = TextOverflow.Ellipsis) }
    val state = @Composable {
        val tint = LocalSkin.current.run { if (good) this.good else warn }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            BeatDot(tint, p.status == Status.PLAYING && good)
            Text(text, color = tint, fontSize = 14.sp)
        }
    }
    val actions = @Composable {
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            FilledTonalButton({ if (p.status == Status.PLAYING) hub.pause() else hub.resume() }, Modifier.weight(1f), enabled = !busy) { Text(if (p.status == Status.PLAYING) "Pausar" else "Reanudar", maxLines = 1) }
            MainButton({ hub.stop() }, Modifier.weight(1f), enabled = !busy) { Text("Detener", maxLines = 1) }
        }
        if (p.source == Source.PHONE && p.status == Status.PLAYING && good) TextButton({ help = true }) { Text("¿No aparece en tu perfil?") }
        if (p.source == Source.PHONE && c == PcConnection.CONNECTED) TextButton({ hub.move() }, enabled = !busy) { Text("Mostrar desde el PC") }
        if (p.source == Source.PC && DiscordDirect.included) TextButton({ hub.move() }, enabled = !busy) { Text("Mostrar desde este móvil") }
    }
    Surface(shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
        if (room.low) Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(12.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
                Cover(p.game, Modifier.size(112.dp))
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { name(TextAlign.Start); Elapsed(p); state() }
            }
            actions()
        } else Column(Modifier.fillMaxWidth().padding(20.dp), Arrangement.spacedBy(12.dp), Alignment.CenterHorizontally) {
            Cover(p.game, Modifier.size((room.height * 0.27f).coerceIn(130.dp, 300.dp)))
            name(TextAlign.Center); Elapsed(p); state(); actions()
        }
    }
}

/** Discord acepta la partida aunque no vaya a mostrarla, así que la app no puede detectarlo: solo explicar cómo arreglarlo. */
@Composable
private fun NotShown(close: () -> Unit) {
    val context = LocalContext.current
    AlertDialog(close, { TextButton({
        close()
        runCatching { context.startActivity(android.content.Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:com.discord"))) }
    }) { Text("Abrir ajustes de Discord") } }, dismissButton = { TextButton(close) { Text("Cerrar") } },
        title = { Text("Si no aparece en Discord") },
        text = { Text(modifier = Modifier.verticalScroll(rememberScrollState()), text = "1. En Discord, abre Configuración > Contenido y redes sociales y activa «Compartir mi actividad».\n\n2. Pulsa «Detener» en LinkPulse. Si cierras Discord con la partida en marcha, puede seguir mostrándola un buen rato.\n\n3. Cierra Discord del todo: en sus ajustes de Android, pulsa «Forzar cierre» y vuelve a abrirlo.\n\n4. Elige otra vez el juego. Si sigue sin salir en tu perfil, repítelo.") })
}

/** Enlace al autor. */
@Composable
private fun Author() {
    val uri = LocalUriHandler.current
    TextButton({ runCatching { uri.openUri("https://github.com/RyLayn") } }, Modifier.fillMaxWidth()) {
        Text("Desarrollado por ", color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text("RyLayn", fontWeight = FontWeight.Bold)
    }
}

@Composable
private fun Strip(title: String, games: List<Game>, size: Dp, play: (Game) -> Unit) {
    if (games.isEmpty()) return
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Text(title, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
        LazyRow(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            items(games, key = { it.id }) { g ->
                Column(Modifier.animateItem().width(size).press("Jugar") { play(g) }, Arrangement.spacedBy(6.dp)) {
                    Cover(g, Modifier.size(size))
                    Text(g.title, fontSize = 13.sp, lineHeight = 17.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}

@Composable
private fun Games(hub: Hub, room: Room, play: (Game) -> Unit) {
    val games by hub.games.collectAsStateWithLifecycle()
    val favorites by hub.favorites.collectAsStateWithLifecycle()
    var text by rememberSaveable { mutableStateOf("") }
    var filter by rememberSaveable { mutableIntStateOf(0) }
    var selected by remember { mutableStateOf<Game?>(null) }
    var adding by remember { mutableStateOf(false) }
    var list by remember { mutableStateOf<List<Game>?>(null) }
    val grid = rememberLazyGridState()
    val today = LocalDate.now()
    var applied by rememberSaveable { mutableStateOf("0|") }
    LaunchedEffect(games, text, filter, if (filter == 3) favorites else null) {
        val all = games ?: return@LaunchedEffect
        if (list != null && text.isNotEmpty()) delay(120) // No busca en cada pulsación.
        list = withContext(Dispatchers.Default) {
            search(when (filter) { 1 -> all.filter { it.platform == 2 }; 2 -> all.filter { it.platform == 1 }; 3 -> all.filter { it.id in favorites }; 4 -> released(all, today); 5 -> upcoming(all, today); 6 -> all.filter { it.custom }; else -> all }, text)
        }
        // Al volver a la pestaña, o al llegar juegos nuevos, se queda donde estaba.
        if (applied != "$filter|$text") { applied = "$filter|$text"; grid.scrollToItem(0) }
    }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp).padding(top = if (room.low) 8.dp else 16.dp), Arrangement.spacedBy(10.dp)) {
        val focus = LocalFocusManager.current
        val search = @Composable { m: Modifier -> OutlinedTextField(text, { text = it }, m, placeholder = { Text("Buscar entre ${games?.size ?: "los"} juegos", maxLines = 1, overflow = TextOverflow.Ellipsis) }, singleLine = true,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { focus.clearFocus() }),
            trailingIcon = if (text.isEmpty()) null else ({ IconButton({ text = "" }) { Icon(painterResource(R.drawable.ic_close), "Borrar búsqueda") } })) }
        val filters = @Composable { m: Modifier -> LazyRow(m, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            items(listOf("Todos", "Switch 2", "Switch", "Favoritos", "Novedades", "Próximos", "Añadidos por mí").withIndex().toList()) { (i, label) -> Chip(filter == i, { filter = i }, { Text(label) }) }
        } }
        if (room.wide) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) { search(Modifier.weight(0.42f)); filters(Modifier.weight(0.58f)) }
        else { search(Modifier.fillMaxWidth()); filters(Modifier.fillMaxWidth()) }
        val shown = list
        if (shown == null) Box(Modifier.fillMaxSize(), Alignment.Center) { CircularProgressIndicator() }
        else LazyVerticalGrid(GridCells.Adaptive((LocalSkin.current.covers.dp * if (room.width >= 840.dp && !room.low) 1.35f else 1f).dp), Modifier.fillMaxSize(), grid, PaddingValues(bottom = 16.dp), verticalArrangement = Arrangement.spacedBy(14.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            items(shown, key = { it.id }) { g ->
                Column(Modifier.press { selected = g }, Arrangement.spacedBy(6.dp)) {
                    Cover(g, Modifier.fillMaxWidth().aspectRatio(1f))
                    Text(g.title, fontSize = 13.sp, lineHeight = 17.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
                    if (g.upcoming(today.toString())) Text("Sale el ${day(g.released!!)}", color = MaterialTheme.colorScheme.primary, fontSize = 12.sp, lineHeight = 16.sp)
                }
            }
            item(span = { androidx.compose.foundation.lazy.grid.GridItemSpan(maxLineSpan) }) {
                Column(Modifier.fillMaxWidth().padding(vertical = 8.dp), Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally) {
                    Note(if (shown.isEmpty()) "No hay juegos aquí." else "¿No encuentras el tuyo?")
                    LineButton({ adding = true }) { Text("Añadir un juego") }
                }
            }
        }
    }
    selected?.let { GameSheet(hub, it, it.id in favorites, play) { selected = null } }
    if (adding) AddDialog(hub, text) { adding = false }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun GameSheet(hub: Hub, g: Game, favorite: Boolean, play: (Game) -> Unit, close: () -> Unit) = ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), Arrangement.spacedBy(12.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Cover(g, Modifier.size(120.dp))
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(g.title, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                Note(listOfNotNull(g.platformName, g.publisher, g.released?.let { if (g.upcoming(LocalDate.now().toString())) "Sale el ${day(it)}" else it.take(4) }).joinToString("\n"))
            }
        }
        MainButton({ close(); play(g) }, Modifier.fillMaxWidth()) { Text("Jugar") }
        LineButton({ hub.toggleFavorite(g) }, Modifier.fillMaxWidth()) {
            Icon(painterResource(R.drawable.ic_star), null, Modifier.size(18.dp), tint = if (favorite) LocalSkin.current.warn else MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.width(8.dp))
            Text(if (favorite) "Quitar de favoritos" else "Añadir a favoritos")
        }
        if (g.custom) TextButton({ close(); hub.deleteCustom(g) }, Modifier.fillMaxWidth()) { Text("Eliminar juego", color = MaterialTheme.colorScheme.error) }
    }
}

@Composable
private fun AddDialog(hub: Hub, initial: String, close: () -> Unit) {
    var title by rememberSaveable { mutableStateOf(initial) }
    var cover by rememberSaveable { mutableStateOf("") }
    var platform by rememberSaveable { mutableIntStateOf(2) }
    val problem = coverProblem(cover)
    AlertDialog(close, confirmButton = { TextButton(onClick = { hub.addCustom(title, platform, cover); close() }, enabled = title.isNotBlank() && problem == null) { Text("Añadir") } },
        dismissButton = { TextButton(close) { Text("Cancelar") } }, title = { Text("Añadir un juego") }, text = {
            Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(10.dp)) {
                OutlinedTextField(title, { title = it.take(200) }, label = { Text("Nombre") }, singleLine = true)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Chip(platform == 2, { platform = 2 }, { Text("Switch 2") }); Chip(platform == 1, { platform = 1 }, { Text("Switch") }) }
                OutlinedTextField(cover, { cover = it }, label = { Text("Dirección de la portada (opcional)") }, singleLine = true, isError = problem != null, supportingText = problem?.let { { Text(it) } })
            }
        })
}

@Composable
private fun History(hub: Hub) {
    val connection by hub.pc.connection.collectAsStateWithLifecycle()
    val shown by hub.shown.collectAsStateWithLifecycle()
    var list by remember { mutableStateOf<List<Session>?>(null) }
    var fromPc by remember { mutableStateOf(false) }
    LaunchedEffect(connection, shown?.status, shown?.game?.id) {
        // El PC reúne las partidas de ambos; sin PC se ven las de este móvil.
        val remote = if (connection == PcConnection.CONNECTED) runCatching { hub.pc.history() }.getOrNull() else null
        fromPc = remote != null
        list = remote ?: withContext(Dispatchers.IO) { hub.store.sessions() }
    }
    val sessions = list ?: return
    LazyColumn(Modifier.fillMaxHeight().widthIn(max = 840.dp), contentPadding = PaddingValues(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        item { Title("Historial") }
        item { Note(if (fromPc) "Partidas del PC y de este móvil." else "Partidas publicadas desde este móvil. Conecta el PC para verlas todas.") }
        if (sessions.isEmpty()) item { Note("Todavía no hay partidas.") }
        items(sessions) { s ->
            Row(Modifier.animateItem(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Cover(s.game, Modifier.size(56.dp))
                Column(Modifier.weight(1f)) {
                    Text(s.game.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.Medium)
                    Note(DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT).format(Date(s.start * 1000)))
                }
                Text(duration(s.seconds), fontSize = 14.sp, maxLines = 1)
            }
        }
    }
}

/** Categorías. En pantallas anchas se ven la lista y el contenido a la vez; en un móvil, primero la lista. */
@Composable
private fun Settings(hub: Hub, room: Room, section: Section?, open: (Section?) -> Unit) {
    val motion = LocalSkin.current.motion
    if (room.width >= 700.dp) {
        val shown = section ?: Section.LOOK
        Row(Modifier.fillMaxSize().widthIn(max = 1100.dp).padding(horizontal = 16.dp), Arrangement.spacedBy(20.dp)) {
            Column(Modifier.width(250.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(vertical = 16.dp), Arrangement.spacedBy(4.dp)) {
                Title("Ajustes")
                Spacer(Modifier.height(4.dp))
                Section.entries.forEach { SectionRow(it, it == shown, false) { open(it) } }
            }
            key(shown) { Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(vertical = 16.dp), Arrangement.spacedBy(16.dp)) { Title(shown.label); SectionBody(hub, shown) } }
        }
        return
    }
    BackHandler(section != null) { open(null) }
    AnimatedContent(section, Modifier.fillMaxSize(), {
        val side = if (targetState != null) 1 else -1
        if (motion) (slideInHorizontally(tween(240)) { side * it / 8 } + fadeIn(tween(200, 40))) togetherWith fadeOut(tween(90)) else still
    }, label = "ajustes") { s ->
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), Arrangement.spacedBy(if (s == null) 8.dp else 16.dp)) {
            if (s == null) {
                Title("Ajustes")
                Spacer(Modifier.height(4.dp))
                Section.entries.forEach { SectionRow(it, false, true) { open(it) } }
                Author()
            } else {
                Row(Modifier.offset(x = (-12).dp), verticalAlignment = Alignment.CenterVertically) { IconButton({ open(null) }) { Icon(painterResource(R.drawable.ic_back), "Volver a Ajustes") }; Title(s.label) }
                SectionBody(hub, s)
            }
        }
    }
}

@Composable
private fun SectionRow(s: Section, selected: Boolean, full: Boolean, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Surface(shape = RoundedCornerShape(14.dp), color = if (selected) colors.primaryContainer else if (full) colors.surfaceContainer else Color.Transparent) {
        Row(Modifier.fillMaxWidth().heightIn(min = if (full) 68.dp else 48.dp).selectable(selected, role = Role.Tab, onClick = onClick).padding(horizontal = 16.dp, vertical = 10.dp), Arrangement.spacedBy(16.dp), Alignment.CenterVertically) {
            Icon(painterResource(s.icon), null, tint = colors.primary)
            Column(Modifier.weight(1f)) { Text(s.label, fontSize = 16.sp, fontWeight = FontWeight.Medium); if (full) Note(s.note) }
            if (full) Icon(painterResource(R.drawable.ic_next), null, tint = colors.onSurfaceVariant)
        }
    }
}

@Composable
private fun SectionBody(hub: Hub, section: Section) = when (section) {
    Section.LOOK -> LookPanel(hub)
    Section.PC -> PcPanel(hub)
    Section.DISCORD -> DiscordPanels(hub)
    Section.CATALOG -> CatalogPanel(hub)
    Section.ABOUT -> Panel("LinkPulse") {
        Note("Versión ${BuildConfig.VERSION_NAME}. No oficial: sin relación con Nintendo ni Discord. Portadas y nombres: Nintendo.")
        Note("Tus favoritos, historial y ajustes se guardan en este móvil. Si vinculas un PC, se comparten con él.")
        Author()
    }
}

@Composable
private fun PcPanel(hub: Hub) {
    val connection by hub.pc.connection.collectAsStateWithLifecycle()
    val name by hub.pc.pcName.collectAsStateWithLifecycle()
    var pasting by rememberSaveable { mutableStateOf(false) }
    val accept: (String) -> Unit = { t -> PairingLink.parse(t.trim())?.let { hub.pairing.value = Pairing(it) } ?: run { hub.message.value = "Ese código no es de LinkPulse." } }
    val scan = rememberLauncherForActivityResult(ScanContract()) { r -> r.contents?.let(accept) }
    Panel("Conexión") {
        Note(when (connection) {
            PcConnection.UNPAIRED -> "En el PC, abre Configuración > Móvil, activa el control y pulsa «Vincular móvil». Después escanea el código."
            PcConnection.CONNECTED -> "Conectado a $name."
            PcConnection.REJECTED -> "$name ya no reconoce este móvil. Vincúlalo otra vez."
            PcConnection.SEARCHING -> "Buscando $name. Debe estar encendido, con la app abierta y en la misma red Wi-Fi."
        })
        MainButton({ scan.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setPrompt("Apunta al código que muestra el PC").setBeepEnabled(false).setOrientationLocked(false)) }, Modifier.fillMaxWidth()) { Text("Escanear código") }
        LineButton({ pasting = true }, Modifier.fillMaxWidth()) { Text("Pegar enlace") }
        if (connection != PcConnection.UNPAIRED) TextButton({ hub.pc.unpair() }) { Text("Olvidar este PC", color = MaterialTheme.colorScheme.error) }
    }
    if (pasting) {
        var pasted by rememberSaveable { mutableStateOf("") }
        AlertDialog({ pasting = false }, confirmButton = { TextButton(onClick = { pasting = false; accept(pasted) }, enabled = pasted.isNotBlank()) { Text("Vincular") } }, dismissButton = { TextButton({ pasting = false }) { Text("Cancelar") } },
            title = { Text("Pegar enlace") }, text = { OutlinedTextField(pasted, { pasted = it }, label = { Text("Enlace copiado en el PC") }) })
    }
}

@Composable
private fun DiscordPanels(hub: Hub) {
    val target by hub.target.collectAsStateWithLifecycle()
    val direct by DiscordDirect.state.collectAsStateWithLifecycle()
    var text by rememberSaveable { mutableStateOf(hub.store.platformText) }
    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        if (DiscordDirect.included) Panel("Quién lo muestra") {
            Column(Modifier.selectableGroup()) {
                Target.entries.forEach { t ->
                    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).selectable(target == t, role = Role.RadioButton) { hub.setTarget(t) }, verticalAlignment = Alignment.CenterVertically) {
                        RadioButton(target == t, null); Spacer(Modifier.width(10.dp)); Text(t.label)
                    }
                }
            }
            Note("Automático usa el PC cuando está conectado y este móvil cuando no.")
        }
        Panel("En este móvil") {
            Note(when (direct) {
                DiscordDirect.State.NO_SDK -> "Esta versión no incluye el componente oficial de Discord, así que solo puede mostrar tu juego a través del PC. Sin PC guarda el tiempo jugado."
                DiscordDirect.State.NO_DISCORD -> "Instala la app de Discord e inicia sesión en ella para mostrar tu juego sin el PC."
                else -> "Usa la sesión de tu app de Discord. No pide contraseña. Estado: ${phoneStatus(direct).replaceFirstChar(Char::lowercase)}."
            }, if (direct == DiscordDirect.State.NO_SDK || direct == DiscordDirect.State.NO_DISCORD) LocalSkin.current.warn else MaterialTheme.colorScheme.onSurfaceVariant)
            if (DiscordDirect.included) {
                val focus = LocalFocusManager.current
                var editing by remember { mutableStateOf(false) }
                // La partida en curso se actualiza al terminar de escribir, no con cada letra.
                OutlinedTextField(text, { text = it.take(100); hub.store.platformText = text }, Modifier.fillMaxWidth().onFocusChanged { if (editing && !it.isFocused) hub.publish(); editing = it.isFocused },
                    label = { Text("Texto bajo el juego") }, singleLine = true, keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done), keyboardActions = KeyboardActions(onDone = { focus.clearFocus() }))
            }
        }
    }
}

@Composable
private fun CatalogPanel(hub: Hub) {
    Panel("Catálogo") {
        val games by hub.games.collectAsStateWithLifecycle()
        val note by hub.catalogNote.collectAsStateWithLifecycle()
        Note("${games?.size ?: 0} juegos. La app busca sola los nuevos en la web de Nintendo, dos veces al día.")
        note?.let { Note(it, MaterialTheme.colorScheme.onSurface) }
        LineButton({ hub.checkCatalog(force = true) }, Modifier.fillMaxWidth()) { Text("Buscar juegos nuevos ahora") }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun <T> Options(title: String, all: List<Pair<String, T>>, current: T, set: (T) -> Unit) {
    Text(title, fontSize = 14.sp, fontWeight = FontWeight.Medium)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { all.forEach { (label, value) -> Chip(value == current, { set(value) }, { Text(label) }) } }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Swatches(title: String, all: List<Swatch>, current: String, set: (String) -> Unit) {
    Text(title, fontSize = 14.sp, fontWeight = FontWeight.Medium)
    val ring = MaterialTheme.colorScheme.onSurface
    FlowRow(Modifier.selectableGroup(), horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        all.forEach { s ->
            val chosen by animateFloatAsState(if (s.id == current) 1f else 0f, if (LocalSkin.current.motion) spring() else snap(), label = "color")
            Box(Modifier.size(48.dp).selectable(s.id == current, role = Role.RadioButton) { set(s.id) }.semantics { contentDescription = s.name }.drawBehind {
                drawCircle(Brush.linearGradient(listOf(s.main.color(), s.second.color())), size.minDimension * (0.34f - 0.03f * chosen))
                if (chosen > 0) drawCircle(ring.copy(alpha = chosen), size.minDimension * 0.42f, style = Stroke(2.5.dp.toPx()))
            })
        }
    }
}

@Composable
private fun LookPanel(hub: Hub) = Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
    val look by hub.look.collectAsStateWithLifecycle()
    Panel("Tema y color") {
        Options("Modo", Tone.entries.map { it.label to it }, look.tone) { hub.setLook(look.copy(tone = it)) }
        Swatches("Colores", Swatch.all.filter { !it.fromGames }, look.color) { hub.setLook(look.copy(color = it)) }
        Swatches("Inspirados en videojuegos", Swatch.all.filter { it.fromGames }, look.color) { hub.setLook(look.copy(color = it)) }
        Options("Automático o a tu gusto", listOf("Color del juego" to Swatch.OF_GAME, "A tu gusto" to Swatch.CUSTOM), look.color) { hub.setLook(look.copy(color = it)) }
        Note(when (look.color) { Swatch.OF_GAME -> "Cambia solo con la portada del juego que elijas."; Swatch.CUSTOM -> "Mueve el tono hasta que te guste."; else -> "Elegido: ${Swatch.find(look.color).name}." })
        if (look.color == Swatch.CUSTOM) Column {
            Box(Modifier.fillMaxWidth().padding(horizontal = 10.dp).height(8.dp).background(Brush.horizontalGradient((0..6).map { Rgb.hsv(it * 60.0 % 360, 0.78, 0.92).color() }), RoundedCornerShape(4.dp)))
            var hue by remember { mutableFloatStateOf(look.hue.toFloat()) }
            Slider(hue, { hue = it }, Modifier.semantics { contentDescription = "Tono del color" }, valueRange = 0f..359f, onValueChangeFinished = { hub.setLook(look.copy(hue = hue.toInt())) })
        }
    }
    Panel("Fondo, portadas y movimiento") {
        Options("Fondo", Backdrop.entries.map { it.label to it }, look.backdrop) { hub.setLook(look.copy(backdrop = it)) }
        Options("Portadas de la lista", CoverScale.entries.map { it.label to it }, look.covers) { hub.setLook(look.copy(covers = it)) }
        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(look.motion, role = Role.Switch) { hub.setLook(look.copy(motion = it)) }, verticalAlignment = Alignment.CenterVertically) {
            Text("Animaciones", Modifier.weight(1f)); Switch(look.motion, null)
        }
    }
}

/** De 2027-03-05 a 05/03/2027. */
private fun day(iso: String) = iso.split('-').reversed().joinToString("/")

@Composable
private fun Panel(title: String, content: @Composable ColumnScope.() -> Unit) = Surface(shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
    Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(10.dp)) { Text(title, fontSize = 17.sp, fontWeight = FontWeight.SemiBold); content() }
}

/** Siempre pide confirmación: un enlace abierto por accidente no debe vincular nada. */
@Composable
private fun PairDialog(p: Pairing, accept: () -> Unit, close: () -> Unit) = AlertDialog({ if (!p.working) close() }, title = { Text("¿Vincular con ${p.link.name}?") },
    text = { if (p.working) LinearProgressIndicator(Modifier.fillMaxWidth()) else Text(p.error ?: "Podrás elegir en este móvil el juego que ese PC muestra en Discord.", Modifier.verticalScroll(rememberScrollState())) },
    confirmButton = { TextButton(accept, enabled = !p.working && p.error == null) { Text("Vincular") } },
    dismissButton = { TextButton(close, enabled = !p.working) { Text(if (p.error == null) "Cancelar" else "Cerrar") } })
