package com.switch2presence.mobile

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.*
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.rememberLazyListState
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
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.listSaver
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
import androidx.compose.ui.semantics.heading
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
import java.io.File
import java.time.LocalDate
import java.util.Locale

private enum class Tab(private val es: String, val icon: Int) {
    HOME("Inicio", R.drawable.ic_home), GAMES("Juegos", R.drawable.ic_games), HISTORY("Historial", R.drawable.ic_history), SETTINGS("Ajustes", R.drawable.ic_tune);
    val label get() = tr(es)
}

/** Con la letra del sistema muy grande, el nombre completo importa más que su tamaño. */
@Composable
private fun TabLabel(t: Tab) = Text(t.label, fontSize = (12 * minOf(1f, 1.15f / LocalDensity.current.fontScale)).sp, maxLines = 1, softWrap = false)

/** Dos botones comparten el ancho: con la letra muy grande, la palabra entera importa más que su tamaño. */
@Composable
private fun ActionText(text: String) = Text(text, fontSize = (14 * minOf(1f, 1.3f / LocalDensity.current.fontScale)).sp, maxLines = 1, softWrap = false)

private enum class Section(private val es: String, private val noteEs: String, val icon: Int) {
    LOOK("Apariencia", "Tema, colores, fondo y animaciones", R.drawable.ic_palette), PLAY("Partidas", "Límite de horas y botón rápido", R.drawable.ic_history), PC("Tu PC", "Usa el móvil como mando a distancia", R.drawable.ic_computer),
    DISCORD("Discord", "Quién lo muestra y qué se ve", R.drawable.ic_chat), CATALOG("Juegos", "Catálogo, novedades y portadas", R.drawable.ic_games), ABOUT("Acerca de", "Versión y autor", R.drawable.ic_info);
    val label get() = tr(es)
    val note get() = tr(noteEs)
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
    /** Juego cuya ficha se abrió desde Inicio o Historial. */
    var opened by rememberSaveable(stateSaver = GameSaver) { mutableStateOf(null) }
    val snack = remember { SnackbarHostState() }
    val message by hub.message.collectAsStateWithLifecycle()
    val pairing by hub.pairing.collectAsStateWithLifecycle()
    LaunchedEffect(message) { message?.let { hub.message.value = null; hub.scope.launch { snack.showSnackbar(it, duration = SnackbarDuration.Long) } } }
    val connection by hub.pc.connection.collectAsStateWithLifecycle()
    val shown by hub.shown.collectAsStateWithLifecycle()
    LaunchedEffect(connection, shown?.status, shown?.game?.id) { hub.loadRecord() }
    LaunchedEffect(tab) { hub.refreshDay() } // Pudo pasar la medianoche con la app abierta.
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
                }, label = tr("pestaña")) { t ->
                    // Cada pestaña recuerda su búsqueda y su posición al volver.
                    saved.SaveableStateProvider(t.name) {
                        Box(Modifier.fillMaxSize(), Alignment.TopCenter) {
                            when (t) {
                                Tab.HOME -> Home(hub, room, play, { game -> opened = game }, { tab = Tab.GAMES }, { section = Section.PC; tab = Tab.SETTINGS }, askNotifications)
                                Tab.GAMES -> Games(hub, room, play)
                                Tab.HISTORY -> History(hub, play) { opened = it }
                                Tab.SETTINGS -> Settings(hub, room, section) { section = it }
                            }
                        }
                    }
                }
            }
        }
    }
    opened?.let { g -> val liked by hub.favorites.collectAsStateWithLifecycle(); GameSheet(hub, g, g.id in liked, play) { opened = null } }
    pairing?.let { PairDialog(it, hub::pair) { hub.pairing.value = null } }
}

/** Para que girar el móvil no cierre la ficha abierta. */
internal val GameSaver = listSaver<Game?, String?>({ g -> if (g == null) emptyList() else listOf(g.id, g.title, g.platform.toString(), g.cover, g.alt, g.publisher, g.released) },
    { v -> if (v.isEmpty()) null else Game(v[0]!!, v[1]!!, v[2]!!.toInt(), v[3], v[4], v[5], v[6]) })

@Composable
internal fun Cover(game: Game, modifier: Modifier, large: Boolean = false) {
    var failed by remember(game.id, game.cover) { mutableIntStateOf(0) }
    val context = LocalContext.current
    // La guardada con todo el catálogo está reducida: en grande se prefiere la original si se puede cargar.
    val all = remember(game.id, game.cover) { context.hub.covers.find(game).let { f -> if (large) listOfNotNull(game.cover, f, game.alt) else listOfNotNull(f, game.cover, game.alt) } }
    val url: Any? = all.getOrNull(failed)
    val fade = LocalSkin.current.motion
    val request = remember(url, fade) { url?.let { ImageRequest.Builder(context).data(it).crossfade(if (fade) 180 else 0).build() } }
    Box(modifier.clip(round(10.dp)).background(MaterialTheme.colorScheme.surfaceVariant), Alignment.Center) {
        if (url == null) Icon(painterResource(R.drawable.ic_games), null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
        else AsyncImage(request, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, onError = { (url as? File)?.let(context.hub.covers::check); failed = minOf(failed + 1, all.size) })
    }
}

/** Con relleno propio para que se distinga sobre cualquier fondo. */
@Composable
internal fun Chip(selected: Boolean, onClick: () -> Unit, label: @Composable () -> Unit, line: Boolean = false, icon: (@Composable () -> Unit)? = null) =
    FilterChip(selected, onClick, label, colors = FilterChipDefaults.filterChipColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh, labelColor = MaterialTheme.colorScheme.onSurface, selectedContainerColor = LocalSkin.current.accent, selectedLabelColor = LocalSkin.current.onAccent, iconColor = MaterialTheme.colorScheme.onSurfaceVariant, selectedLeadingIconColor = LocalSkin.current.onAccent), leadingIcon = icon, border = if (line && !selected) androidx.compose.foundation.BorderStroke(1.dp, MaterialTheme.colorScheme.onSurfaceVariant) else null)

@Composable
internal fun LineButton(onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, content: @Composable RowScope.() -> Unit) =
    OutlinedButton(onClick, modifier, enabled, buttonShape, colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.onSurface), content = content)

/** La app está en español: fechas y números también, sea cual sea el idioma del móvil. Se respeta el país si ya es español. */
internal val Spoken: Locale get() = Locale.getDefault().takeIf { it.language == "es" || it.language == "en" } ?: Locale.UK
internal fun count(n: Int) = String.format(Spoken, "%,d", n)

@Composable
internal fun Title(text: String) = Text(text, Modifier.semantics { heading() }, fontSize = 24.sp, fontWeight = FontWeight.Bold)

@Composable
internal fun Note(text: String, color: Color = MaterialTheme.colorScheme.onSurfaceVariant, modifier: Modifier = Modifier) = Text(text, modifier, color = color, fontSize = 14.sp, lineHeight = 20.sp)

@Composable
private fun Home(hub: Hub, room: Room, play: (Game) -> Unit, see: (Game) -> Unit, choose: () -> Unit, settings: () -> Unit, askNotifications: () -> Unit) {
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
        if (!room.low) Column(Modifier.enter(0)) { Note(greeting()); Title("LinkPulse") }
        PcLine(connection, pcName, settings)
        UpdateCard(hub)
        // Solo cuando hace falta: sin cuenta y sin la app de Discord, este móvil no puede mostrar nada.
        val account by hub.account.view.collectAsStateWithLifecycle()
        val invite = connection != PcConnection.CONNECTED && account.state != DiscordAccount.State.IN && (direct == DiscordDirect.State.NO_DISCORD || account.state != DiscordAccount.State.OUT)
        val playing = now?.status.let { it == Status.PLAYING || it == Status.PAUSED } // Con partida, primero el juego y sus botones.
        if (invite && !playing) AccountPanel(hub)
        val motion = LocalSkin.current.motion
        // La clave es el juego: al pausar o avanzar el tiempo no se anima la tarjeta entera.
        AnimatedContent(now, transitionSpec = {
            if (motion) (fadeIn(tween(260, 60)) + scaleIn(tween(320, 60), 0.94f)) togetherWith fadeOut(tween(120)) else still
        }, contentKey = { p -> p?.takeIf { it.status != Status.STOPPED }?.game?.id }, label = "partida") { p -> if (p == null || p.status == Status.STOPPED) {
            ArtCard(Modifier.enter(1)) {
                Column(Modifier.fillMaxWidth().padding(20.dp), Arrangement.spacedBy(12.dp)) {
                    Text(tr("¿A qué juegas?"), fontSize = 20.sp, fontWeight = FontWeight.SemiBold)
                    Note(tr("Elige un juego y aparecerá en tu Discord."))
                    MainButton(choose, Modifier.fillMaxWidth()) { Text(tr("Elegir juego")) }
                    if (p != null) LineButton({ play(p.game) }, Modifier.fillMaxWidth(), enabled = !busy) { Text(tr("Seguir con {0}", p.game.title), maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
            }
        } else Now(hub, room, p, busy, connection, direct, pcDiscord, pcName, see, askNotifications) }
        if (invite && playing) AccountPanel(hub)
    }
    val shelves = @Composable {
        val size = if (room.width >= 840.dp && !room.low) 144.dp else 112.dp
        val record by hub.record.collectAsStateWithLifecycle()
        val personal by hub.personal.collectAsStateWithLifecycle()
        val saved by hub.home.collectAsStateWithLifecycle()
        val blocks = remember(saved, personal.lists) { HomeLayout.of(saved, personal.lists.map { it.id }).filter { it.second }.map { it.first } }
        val cards by hub.cards.collectAsStateWithLifecycle()
        val today = LocalDate.now()
        // Recorrer 20.000 juegos no debe retrasar el dibujo de la pantalla; si no se van a ver, ni se recorren.
        val wanted = HomeLayout.NEW in blocks || HomeLayout.SOON in blocks
        val news by produceState(emptyList<Game>() to emptyList<Game>(), games, today, wanted) {
            val all = games?.takeIf { wanted } ?: return@produceState
            value = withContext(Dispatchers.Default) { all.filter { it.platform == 2 && it.cover != null }.let { new -> released(new, today).take(16) to upcoming(new, today).take(16) } }
        }
        blocks.forEachIndexed { i, id -> key(id) { val enter = Modifier.enter(i + 2); when (id) {
            HomeLayout.WEEK -> record?.let { r -> if (r.count > 0) WeekCard(r, enter) }
            HomeLayout.CODE -> CodeCard(hub, enter)
            HomeLayout.RECENT -> Strip(tr("Recientes"), remember(games, recent, record) { pick(games.orEmpty(), recents(recent, record?.sessions.orEmpty())) }, size, play, enter, action = tr("Jugar"))
            HomeLayout.LIKED -> Strip(tr("Favoritos"), remember(games, favorites) { if (favorites.isEmpty()) emptyList() else games.orEmpty().filter { it.id in favorites } }, size, play, enter, action = tr("Jugar"))
            HomeLayout.PENDING -> Strip(tr("Pendientes de jugar"), remember(games, cards) { pick(games.orEmpty(), cards.values.filter { it.state == CardState.PENDING }.sortedByDescending { it.at }.map { it.game.id }) }, size, see, enter)
            HomeLayout.NEW -> Strip(tr("Recién salidos en Switch 2"), news.first, size, see, enter)
            HomeLayout.SOON -> Strip(tr("Próximamente en Switch 2"), news.second, size, see, enter, dates = true)
            else -> personal.lists.firstOrNull { HomeLayout.LIST + it.id == id }?.let { l ->
                Strip(l.name, remember(games, personal.games, l.id) { personal.of(l.id).let { ids -> if (ids.isEmpty()) emptyList() else games.orEmpty().filter { it.id in ids } } }, size, see, enter, icon = { GlyphIcon(l.icon, l.tint, 20.dp) })
            }
        } } }
        var arranging by rememberSaveable { mutableStateOf(false) }
        TextButton({ arranging = true }, Modifier.fillMaxWidth()) { Text(tr("Personalizar Inicio")) }
        if (arranging) HomeSheet(hub) { arranging = false }
        Author()
    }
    val scroll = rememberScrollState()
    // Al empezar una partida se enseña su tarjeta, aunque la página estuviera más abajo.
    var seen by rememberSaveable { mutableStateOf(now?.game?.id) }
    LaunchedEffect(now?.game?.id) { val id = now?.game?.id; if (id != seen) { seen = id; if (id != null) scroll.scrollTo(0) } }
    val page = Modifier.fillMaxHeight().verticalScroll(scroll).padding(16.dp)
    // Con anchura de sobra, la partida a un lado y los juegos al otro.
    if (room.width >= 700.dp) Row(Modifier.fillMaxSize().widthIn(max = 1200.dp)) {
        Column(page.weight(1f), Arrangement.spacedBy(16.dp)) { card() }
        Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(16.dp), Arrangement.spacedBy(16.dp)) { shelves() }
    } else Column(page.fillMaxWidth(), Arrangement.spacedBy(16.dp)) { card(); shelves() }
}

/** Aviso de versión nueva. Se puede descartar hasta la siguiente. */
@Composable
private fun UpdateCard(hub: Hub) {
    val version by hub.newVersion.collectAsStateWithLifecycle()
    val dismissed by hub.dismissed.collectAsStateWithLifecycle()
    val tell by hub.tellUpdates.collectAsStateWithLifecycle()
    if (!tell || version == null || version == dismissed) return
    val uri = LocalUriHandler.current
    Surface(shape = round(16.dp), color = MaterialTheme.colorScheme.primaryContainer) {
        Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(8.dp)) {
            Text(tr("LinkPulse {0} ya está disponible", version), fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
            Note(tr("Se instala encima de la actual y conserva tus datos."), MaterialTheme.colorScheme.onSurface)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                MainButton({ runCatching { uri.openUri(RELEASES) } }) { Text(tr("Descargar")) }
                TextButton({ hub.dismissUpdate() }) { Text(tr("Ahora no"), color = MaterialTheme.colorScheme.onSurface) }
            }
        }
    }
}

@Composable
private fun PcLine(c: PcConnection, name: String?, settings: () -> Unit) {
    val (text, color) = when (c) {
        PcConnection.UNPAIRED -> tr("Sin PC vinculado. Toca para vincular") to MaterialTheme.colorScheme.onSurfaceVariant
        PcConnection.SEARCHING -> tr("Buscando {0}…", name) to LocalSkin.current.warn
        PcConnection.CONNECTED -> tr("Conectado a {0}", name) to LocalSkin.current.good
        PcConnection.REJECTED -> tr("{0} ya no reconoce este móvil. Vincúlalo otra vez", name) to MaterialTheme.colorScheme.error
    }
    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(onClick = settings), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(10.dp).background(color, RoundedCornerShape(5.dp)))
        Spacer(Modifier.width(10.dp))
        Note(text, MaterialTheme.colorScheme.onBackground)
    }
}

@Composable
private fun Now(hub: Hub, room: Room, p: Playing, busy: Boolean, c: PcConnection, direct: DiscordDirect.State, pcDiscord: String, pcName: String?, see: (Game) -> Unit, askNotifications: () -> Unit) {
    val cards by hub.cards.collectAsStateWithLifecycle()
    val (text, good) = when {
        p.status == Status.PAUSED -> tr("En pausa. No se muestra en Discord") to false
        p.source == Source.PHONE -> phoneStatus(direct) to (direct == DiscordDirect.State.PUBLISHED)
        p.published -> tr("Visible en Discord desde {0}", pcName) to true
        pcDiscord == "Connected" -> tr("Enviando a Discord…") to false
        pcDiscord == "Offline" || pcDiscord == "Connecting" -> tr("El PC está conectando con Discord…") to false
        pcDiscord == "NotResponding" -> tr("Discord no responde en el PC. Reinícialo allí") to false
        else -> tr("Abre Discord en el PC o conecta allí tu cuenta") to false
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
    val card = @Composable { TextButton({ see(p.game) }) { Text(cards[p.game.id]?.line?.ifEmpty { null } ?: tr("Ficha del juego")) } }
    val actions = @Composable {
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            FilledTonalButton({ if (p.status == Status.PLAYING) hub.pause() else hub.resume() }, Modifier.weight(1f), enabled = !busy, shape = buttonShape) { ActionText(if (p.status == Status.PLAYING) tr("Pausar") else tr("Reanudar")) }
            MainButton({ hub.stop() }, Modifier.weight(1f), enabled = !busy) { ActionText(tr("Detener")) }
        }
        if (p.source == Source.PHONE && p.status == Status.PLAYING && good && !DiscordDirect.usesAccount) TextButton({ help = true }) { Text(tr("¿No aparece en tu perfil?")) }
        if (p.source == Source.PHONE && c == PcConnection.CONNECTED) TextButton({ hub.move() }, enabled = !busy) { Text(tr("Mostrar desde el PC")) }
        if (p.source == Source.PC && DiscordDirect.included) TextButton({ askNotifications(); hub.move() }, enabled = !busy) { Text(tr("Mostrar desde este móvil")) }
    }
    val said = @Composable {
        val personal by hub.personal.collectAsStateWithLifecycle()
        val own by hub.pc.ownRevision.collectAsStateWithLifecycle()
        val profiles = p.source == Source.PHONE || own >= 0 // Un PC anterior a la 1.14 no tiene perfiles.
        if (profiles) ProfileChips(personal, p.game.id) { hub.use(it, p.game.id) }
        p.detail?.let { d ->
            val lines = p.lines ?: remember(personal, p.game, d) { hub.linesOf(personal.profileOf(p.game.id), p.game, d) }
            DetailButton(d, listOf(lines.first, lines.second).filter { it.isNotEmpty() }.joinToString("\n"), busy, hub::setDetail)
        }
    }
    ArtCard(Modifier.enter(1)) {
        if (room.low) Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(12.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
                Cover(p.game, Modifier.size(112.dp))
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { name(TextAlign.Start); Elapsed(p); state() }
            }
            card()
            said()
            actions()
        } else Column(Modifier.fillMaxWidth().padding(20.dp), Arrangement.spacedBy(12.dp), Alignment.CenterHorizontally) {
            Cover(p.game, Modifier.size((room.height * 0.27f).coerceIn(130.dp, 300.dp)), large = true)
            name(TextAlign.Center); Elapsed(p); state(); card(); said()
            actions()
        }
    }
}

private fun greeting() = when (java.time.LocalTime.now().hour) { in 6..12 -> tr("Buenos días"); in 13..19 -> tr("Buenas tardes"); else -> tr("Buenas noches") }

/** Tarjeta teñida con la portada desenfocada: ya está calculada, así que solo se amplía. */
@Composable
private fun ArtCard(modifier: Modifier, content: @Composable () -> Unit) {
    val art = LocalArt.current; val motion = LocalSkin.current.motion; val light = LocalSkin.current.palette.light
    Surface(modifier, round(20.dp), MaterialTheme.colorScheme.surfaceContainer) {
        Box {
            Crossfade(art, Modifier.matchParentSize(), if (motion) tween(500) else snap(), label = "portada") { if (it != null) androidx.compose.foundation.Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, alpha = if (light) 0.16f else 0.24f) }
            content()
        }
    }
}

@Composable
private fun WeekCard(r: HistoryData, modifier: Modifier) = Surface(modifier, round(20.dp), MaterialTheme.colorScheme.surfaceContainer) {
    Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(14.dp)) {
        Text(tr("Tu semana"), fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
        Row { Figure(tr("Últimos 7 días"), duration(r.days.sum())); if (r.streak > 0) Figure(tr("Racha"), if (r.streak == 1) tr("1 día") else tr("{0} días", r.streak)) else Figure(tr("Tiempo total"), duration(r.total)) }
        Week(r.days, Modifier.fillMaxWidth())
    }
}

/** Muestra los detalles tal como los ve Discord; al tocarlos se cambian. */
@Composable
private fun DetailButton(d: Detail, text: String, busy: Boolean, set: (Detail) -> Unit) {
    var editing by rememberSaveable { mutableStateOf(false) }
    Surface(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(enabled = !busy, onClickLabel = tr("Cambiar detalles")) { editing = true }, round(12.dp), MaterialTheme.colorScheme.surfaceContainerHigh) {
        Row(Modifier.padding(horizontal = 16.dp, vertical = 10.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Text(text.ifEmpty { tr("Solo el nombre del juego") }, Modifier.weight(1f), fontSize = 15.sp, lineHeight = 20.sp, maxLines = 5, overflow = TextOverflow.Ellipsis)
            Text(tr("Cambiar"), color = MaterialTheme.colorScheme.primary, fontSize = 14.sp, fontWeight = FontWeight.Medium)
        }
    }
    if (editing) DetailDialog(d, { editing = false }) { editing = false; set(it) }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun DetailDialog(d: Detail, close: () -> Unit, save: (Detail) -> Unit) {
    var mode by rememberSaveable { mutableStateOf(d.mode) }
    var players by rememberSaveable { mutableIntStateOf(d.players) }
    var note by rememberSaveable { mutableStateOf(d.note) }
    AlertDialog(close, confirmButton = { TextButton({ save(d.copy(mode = mode, players = players, note = note)) }) { Text(tr("Guardar")) } },
        dismissButton = { TextButton(close) { Text(tr("Cancelar"), color = MaterialTheme.colorScheme.onSurface) } }, title = { Text(tr("¿Cómo juegas?")) }, text = {
            Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(8.dp)) {
                Text(tr("Modo de la consola"), fontSize = 14.sp, fontWeight = FontWeight.Medium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { ConsoleMode.entries.forEach { m -> Chip(mode == m, { mode = m }, { Text(m.label) }, line = true) } }
                if (mode == ConsoleMode.Auto) Note(tr("Dock si el PC recibe la consola por la capturadora; si no, portátil."))
                Text(tr("Jugadores"), fontSize = 14.sp, fontWeight = FontWeight.Medium)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { (1..8).forEach { n -> Chip(players == n, { players = n }, { Text(if (n == 1) tr("Solo yo") else "$n", Modifier.widthIn(min = 18.dp), textAlign = TextAlign.Center) }, line = true) } }
                OutlinedTextField(note, { note = it.take(60) }, Modifier.fillMaxWidth(), label = { Text(tr("Mensaje (opcional)")) }, singleLine = true, supportingText = { Text(tr("Por ejemplo: Rey final. Se borra al cambiar de juego.")) })
            }
        })
}

/** Discord acepta la partida aunque no vaya a mostrarla, así que la app no puede detectarlo: solo explicar cómo arreglarlo. */
@Composable
private fun NotShown(close: () -> Unit) {
    val context = LocalContext.current
    AlertDialog(close, { TextButton({
        close()
        runCatching { context.startActivity(android.content.Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:com.discord"))) }
    }) { Text(tr("Abrir ajustes de Discord")) } }, dismissButton = { TextButton(close) { Text(tr("Cerrar")) } },
        title = { Text(tr("Si no aparece en Discord")) },
        text = { Text(modifier = Modifier.verticalScroll(rememberScrollState()), text = tr("Lo más fiable es conectar tu cuenta en Ajustes > Discord. Si prefieres seguir con la app de Discord:\n\n1. En Discord, abre Configuración > Contenido y redes sociales y activa «Compartir mi actividad».\n\n2. Pulsa «Detener» en LinkPulse. Si cierras Discord con la partida en marcha, puede seguir mostrándola un buen rato.\n\n3. Cierra Discord del todo: en sus ajustes de Android, pulsa «Forzar cierre» y vuelve a abrirlo.\n\n4. Elige otra vez el juego. Si sigue sin salir en tu perfil, repítelo.")) })
}

/** Enlace al autor. */
@Composable
private fun Author() {
    val uri = LocalUriHandler.current
    TextButton({ runCatching { uri.openUri("https://github.com/RyLayn") } }, Modifier.fillMaxWidth()) {
        Text(tr("Desarrollado por "), color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text("RyLayn", fontWeight = FontWeight.Bold)
    }
}

@Composable
private fun Strip(title: String, games: List<Game>, size: Dp, play: (Game) -> Unit, modifier: Modifier = Modifier, dates: Boolean = false, action: String = tr("Ver la ficha"), icon: (@Composable () -> Unit)? = null) {
    if (games.isEmpty()) return
    val motion = LocalSkin.current.motion
    Column(modifier, Arrangement.spacedBy(10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) { icon?.invoke(); Text(title, Modifier.semantics { heading() }, fontSize = 18.sp, fontWeight = FontWeight.SemiBold) }
        LazyRow(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            items(games, key = { it.id }) { g ->
                Column((if (motion) Modifier.animateItem() else Modifier).width(size).press(action) { play(g) }, Arrangement.spacedBy(6.dp)) {
                    Cover(g, Modifier.size(size))
                    Text(g.title, fontSize = 13.sp, lineHeight = 17.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
                    if (dates) g.released?.let { Text(day(it), color = MaterialTheme.colorScheme.primary, fontSize = 12.sp, lineHeight = 16.sp) }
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
    val personal by hub.personal.collectAsStateWithLifecycle()
    val cards by hub.cards.collectAsStateWithLifecycle()
    /** «0» a «6»: los de siempre; «lista:…» o «filtro:…»: los del usuario. */
    var tab by rememberSaveable { mutableStateOf("0") }
    /** Condiciones que se suman a lo elegido. */
    var extra by rememberSaveable(stateSaver = FilterSaver) { mutableStateOf(GameFilter()) }
    var filtering by rememberSaveable { mutableStateOf(false) }
    var editing by rememberSaveable { mutableStateOf<String?>(null) }
    val mine = personal.lists.firstOrNull { "lista:" + it.id == tab }
    val saved = personal.filters.firstOrNull { "filtro:" + it.id == tab }
    val filter = tab.toIntOrNull() ?: 0
    val wanted = extra.copy(list = mine?.id ?: extra.list?.takeIf { l -> personal.lists.any { it.id == l } })
    fun choose(key: String, conditions: GameFilter? = null) {
        if (conditions != null) extra = conditions else if (tab.toIntOrNull() == null || key.toIntOrNull() == null) { if (key != tab) extra = GameFilter() }
        tab = key
    }
    LaunchedEffect(tab, mine == null && saved == null) { if (tab.toIntOrNull() == null && mine == null && saved == null) choose("0") } // Se borró, aquí o en el PC.
    var selected by rememberSaveable(stateSaver = GameSaver) { mutableStateOf(null) }
    var adding by rememberSaveable { mutableStateOf(false) }
    var list by remember { mutableStateOf<List<Game>?>(null) }
    val grid = rememberLazyGridState()
    val today = LocalDate.now()
    var applied by rememberSaveable { mutableStateOf<String?>(null) }
    LaunchedEffect(games, text, tab, wanted, if (filter == 3 || wanted.favorites) favorites else null, if (wanted.state != null || wanted.stars > 0) cards else null, if (wanted.list != null) personal.games else null) {
        val all = games ?: return@LaunchedEffect
        if (list != null && text.isNotEmpty()) delay(120) // No busca en cada pulsación.
        list = withContext(Dispatchers.Default) {
            search(when (filter) { 1 -> all.filter { it.platform == 2 }; 2 -> all.filter { it.platform == 1 }; 3 -> all.filter { it.id in favorites }; 4 -> released(all, today); 5 -> upcoming(all, today); 6 -> all.filter { it.custom }; else -> all }.let { l -> if (wanted.conditions == 0) l else l.filter { wanted.matches(it, favorites, cards, personal.games) } }, text)
        }
        // Al volver a la pestaña, o al llegar juegos nuevos, se queda donde estaba.
        val now = "$tab|$text|${wanted.copy(id = "", name = "", order = 0)}"
        if (applied != now) { if (applied != null) grid.scrollToItem(0); applied = now }
    }
    Column(Modifier.fillMaxSize().padding(horizontal = 16.dp).padding(top = if (room.low) 8.dp else 16.dp), Arrangement.spacedBy(10.dp)) {
        val focus = LocalFocusManager.current
        val search = @Composable { m: Modifier -> OutlinedTextField(text, { text = it }, m, placeholder = { Text(games?.let { tr("Buscar entre {0} juegos", count(it.size)) } ?: tr("Buscar un juego"), maxLines = 1, overflow = TextOverflow.Ellipsis) }, singleLine = true,
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { focus.clearFocus() }),
            trailingIcon = if (text.isEmpty()) null else ({ IconButton({ text = "" }) { Icon(painterResource(R.drawable.ic_close), tr("Borrar búsqueda")) } })) }
        val chips = rememberLazyListState()
        // Una lista recién creada o elegida debe quedar a la vista.
        LaunchedEffect(tab, personal.lists.size, personal.filters.size) {
            val at = tab.toIntOrNull() ?: personal.lists.indexOf(mine).takeIf { it >= 0 }?.plus(7) ?: personal.filters.indexOf(saved).takeIf { it >= 0 }?.plus(7 + personal.lists.size) ?: return@LaunchedEffect
            val v = chips.layoutInfo.visibleItemsInfo.firstOrNull { it.index == at }
            if (v == null || v.offset < 0 || v.offset + v.size > chips.layoutInfo.viewportEndOffset) chips.animateScrollToItem((at - 1).coerceAtLeast(0))
        }
        val filters = @Composable { m: Modifier -> LazyRow(m, chips, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            items(listOf(tr("Todos"), "Switch 2", "Switch", tr("Favoritos"), tr("Novedades"), tr("Próximos"), tr("Añadidos por mí")).withIndex().toList()) { (i, label) -> Chip(tab == "$i", { choose("$i") }, { Text(label) }) }
            items(personal.lists, key = { "l" + it.id }) { l -> val key = "lista:" + l.id; Chip(tab == key, { choose(key) }, { Text(l.name) }, icon = { GlyphIcon(l.icon, if (tab == key) LocalSkin.current.onAccent else l.tint) }) }
            items(personal.filters, key = { "f" + it.id }) { f -> val key = "filtro:" + f.id; Chip(tab == key, { choose(key, f) }, { Text(f.name) }, icon = { Icon(painterResource(R.drawable.ic_filter), null, Modifier.size(18.dp)) }) }
            item(key = "nueva") { TextButton({ editing = "" }) { Text(tr("+ Lista")) } }
        } }
        if (room.wide) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) { search(Modifier.weight(0.42f)); filters(Modifier.weight(0.58f)) }
        else { search(Modifier.fillMaxWidth()); filters(Modifier.fillMaxWidth()) }
        val shown = list
        val look by hub.look.collectAsStateWithLifecycle()
        Row(Modifier.fillMaxWidth().height(40.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(shown?.let { if (it.size == 1) tr("1 juego") else tr("{0} juegos", count(it.size)) }.orEmpty(), Modifier.weight(1f), color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (mine != null) Tool(R.drawable.ic_edit, tr("Cambiar lista"), false) { editing = mine.id }
            val n = extra.conditions
            Tool(R.drawable.ic_filter, if (n == 0) tr("Filtros") else tr("Filtros ({0})", n), n > 0) { filtering = true }
            Spacer(Modifier.width(8.dp))
            LibraryView.entries.forEach { v -> Tool(when (v) { LibraryView.GRID -> R.drawable.ic_grid; LibraryView.LIST -> R.drawable.ic_list; LibraryView.COVERS -> R.drawable.ic_image }, v.label, look.view == v) { hub.setLook(look.copy(view = v)) } }
        }
        if (shown == null) Box(Modifier.fillMaxSize(), Alignment.Center) { CircularProgressIndicator() }
        else LazyVerticalGrid(GridCells.Adaptive(if (look.view == LibraryView.LIST) 300.dp else (look.covers.dp * (if (room.width >= 840.dp && !room.low) 1.35f else 1f) * (if (look.view == LibraryView.COVERS) 1.45f else 1f)).dp), Modifier.fillMaxSize().fresh(look.view), grid, PaddingValues(bottom = 16.dp), verticalArrangement = Arrangement.spacedBy(if (look.view == LibraryView.LIST) 4.dp else 14.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            items(shown, key = { it.id }, contentType = { look.view }) { g ->
                if (look.view == LibraryView.LIST) GameLine(g, g.id in favorites, today.toString()) { selected = g }
                else if (look.view == LibraryView.COVERS) GameArt(g, g.id in favorites) { selected = g }
                else Column(Modifier.press { selected = g }, Arrangement.spacedBy(6.dp)) {
                    Cover(g, Modifier.fillMaxWidth().aspectRatio(1f))
                    Text(g.title, fontSize = 13.sp, lineHeight = 17.sp, maxLines = 3, overflow = TextOverflow.Ellipsis)
                    if (g.upcoming(today.toString())) Text(tr("Sale el {0}", day(g.released!!)), color = MaterialTheme.colorScheme.primary, fontSize = 12.sp, lineHeight = 16.sp)
                }
            }
            item(span = { androidx.compose.foundation.lazy.grid.GridItemSpan(maxLineSpan) }) {
                Column(Modifier.fillMaxWidth().padding(vertical = 8.dp), Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally) {
                    Note(if (shown.isEmpty()) (if (mine != null && text.isEmpty() && extra.conditions == 0) tr("Esta lista está vacía. Toca un juego y añádelo desde su ficha.") else if (extra.conditions > 0) tr("Ningún juego cumple estas condiciones.") else tr("No hay juegos aquí.")) else tr("¿No encuentras el tuyo?"))
                    LineButton({ adding = true }) { Text(tr("Añadir un juego")) }
                }
            }
        }
    }
    selected?.let { GameSheet(hub, it, it.id in favorites, play) { selected = null } }
    if (adding) AddDialog(hub, text) { adding = false }
    if (filtering) FilterSheet(hub, personal, extra, saved, mine != null, filter, { extra = it }, { choose("filtro:" + it.id, it) }) { filtering = false }
    editing?.let { id -> ListSheet(hub, personal.lists.firstOrNull { it.id == id }, { choose("lista:" + it.id) }) { editing = null } }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun GameSheet(hub: Hub, g: Game, favorite: Boolean, play: (Game) -> Unit, close: () -> Unit) = ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), Arrangement.spacedBy(12.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Cover(g, Modifier.size(120.dp))
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(g.title, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                Note(listOfNotNull(g.platformName, g.publisher, g.released?.let { if (g.upcoming(LocalDate.now().toString())) tr("Sale el {0}", day(it)) else it.take(4) }).joinToString("\n"))
            }
        }
        val record by hub.record.collectAsStateWithLifecycle()
        record?.top?.firstOrNull { it.game.id == g.id }?.let { Note(tr("Has jugado {0} en {1}.", duration(it.seconds), if (it.sessions == 1) tr("1 partida") else tr("{0} partidas", count(it.sessions)))) }
        MainButton({ close(); play(g) }, Modifier.fillMaxWidth()) { Text(tr("Jugar")) }
        CardTabs(hub, g)
        LineButton({ hub.toggleFavorite(g) }, Modifier.fillMaxWidth()) {
            Icon(painterResource(R.drawable.ic_star), null, Modifier.size(18.dp), tint = if (favorite) LocalSkin.current.warn else MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.width(8.dp))
            Text(if (favorite) tr("Quitar de favoritos") else tr("Añadir a favoritos"))
        }
        if (g.custom) {
            var sure by remember { mutableStateOf(false) }
            TextButton({ sure = true }, Modifier.fillMaxWidth()) { Text(tr("Eliminar juego"), color = MaterialTheme.colorScheme.error) }
            if (sure) Confirm(tr("¿Eliminar {0}?", g.title), tr("Se quitará de tu lista. Las partidas ya jugadas siguen en el historial."), tr("Eliminar"), { sure = false }) { close(); hub.deleteCustom(g) }
        }
    }
}

@Composable
internal fun Confirm(title: String, text: String, action: String, close: () -> Unit, accept: () -> Unit) = AlertDialog(close,
    confirmButton = { TextButton({ close(); accept() }) { Text(action, color = MaterialTheme.colorScheme.error) } }, dismissButton = { TextButton(close) { Text(tr("Cancelar"), color = MaterialTheme.colorScheme.onSurface) } }, title = { Text(title) }, text = { Text(text, Modifier.verticalScroll(rememberScrollState())) })

@Composable
private fun AddDialog(hub: Hub, initial: String, close: () -> Unit) {
    var title by rememberSaveable { mutableStateOf(initial) }
    var cover by rememberSaveable { mutableStateOf("") }
    var platform by rememberSaveable { mutableIntStateOf(2) }
    val problem = coverProblem(cover)
    AlertDialog(close, confirmButton = { TextButton(onClick = { hub.addCustom(title, platform, cover); close() }, enabled = title.isNotBlank() && problem == null) { Text(tr("Añadir")) } },
        dismissButton = { TextButton(close) { Text(tr("Cancelar")) } }, title = { Text(tr("Añadir un juego")) }, text = {
            Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(10.dp)) {
                OutlinedTextField(title, { title = it.take(200) }, label = { Text(tr("Nombre")) }, singleLine = true)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Chip(platform == 2, { platform = 2 }, { Text("Switch 2") }, line = true); Chip(platform == 1, { platform = 1 }, { Text("Switch") }, line = true) }
                OutlinedTextField(cover, { cover = it }, label = { Text(tr("Dirección de la portada (opcional)")) }, singleLine = true, isError = problem != null, supportingText = problem?.let { { Text(it) } })
            }
        })
}

/** Categorías. En pantallas anchas se ven la lista y el contenido a la vez; en un móvil, primero la lista. */
@Composable
private fun Settings(hub: Hub, room: Room, section: Section?, open: (Section?) -> Unit) {
    val motion = LocalSkin.current.motion
    if (room.width >= 700.dp) {
        val shown = section ?: Section.LOOK
        Row(Modifier.fillMaxSize().widthIn(max = 1100.dp).padding(horizontal = 16.dp), Arrangement.spacedBy(20.dp)) {
            Column(Modifier.width(250.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(vertical = 16.dp), Arrangement.spacedBy(4.dp)) {
                Title(tr("Ajustes"))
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
                Title(tr("Ajustes"))
                Spacer(Modifier.height(4.dp))
                Section.entries.forEach { SectionRow(it, false, true) { open(it) } }
                Author()
            } else {
                Row(Modifier.offset(x = (-12).dp), verticalAlignment = Alignment.CenterVertically) { IconButton({ open(null) }) { Icon(painterResource(R.drawable.ic_back), tr("Volver a Ajustes")) }; Title(s.label) }
                SectionBody(hub, s)
            }
        }
    }
}

@Composable
private fun SectionRow(s: Section, selected: Boolean, full: Boolean, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Surface(shape = round(14.dp), color = if (selected) colors.primaryContainer else if (full) colors.surfaceContainer else Color.Transparent) {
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
    Section.PLAY -> PlayPanels(hub)
    Section.PC -> PcPanel(hub)
    Section.DISCORD -> DiscordPanels(hub)
    Section.CATALOG -> CatalogPanel(hub)
    Section.ABOUT -> Column(verticalArrangement = Arrangement.spacedBy(16.dp)) { Panel("LinkPulse") {
        Note(tr("Versión {0}. No oficial: sin relación con Nintendo ni Discord. Portadas y nombres: Nintendo.", BuildConfig.VERSION_NAME))
        Note(tr("Tus favoritos, historial y ajustes se guardan en este móvil. Si vinculas un PC, los favoritos y el historial se comparten con él."))
        Author()
    }
        Panel(tr("Versiones nuevas")) {
            val version by hub.newVersion.collectAsStateWithLifecycle()
            val note by hub.updateNote.collectAsStateWithLifecycle()
            val auto by hub.tellUpdates.collectAsStateWithLifecycle()
            val uri = LocalUriHandler.current
            Note(note ?: version?.let { tr("LinkPulse {0} ya está disponible. Se instala encima de la actual y conserva tus datos.", it) } ?: tr("LinkPulse pregunta a GitHub una vez al día. No instala nada por su cuenta."))
            Toggle(tr("Avisar cuando haya una versión nueva"), auto, hub::setTellUpdates)
            LineButton({ hub.checkUpdate(force = true) }, Modifier.fillMaxWidth()) { Text(tr("Comprobar ahora")) }
            LineButton({ runCatching { uri.openUri(RELEASES) } }, Modifier.fillMaxWidth()) { Text(tr("Ver la última versión")) }
        }
    }
}

@Composable
private fun PlayPanels(hub: Hub) = Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
    val limit by hub.limit.collectAsStateWithLifecycle()
    Panel(tr("Si te olvidas de detener la partida")) {
        Note(tr("Se detiene sola tras estas horas seguidas y te avisa. Pausar y reanudar vuelve a empezar la cuenta. Las que publica el PC siguen su propio límite."))
        Options(tr("Detener tras"), listOf(tr("Nunca") to 0, "4 h" to 4, "6 h" to 6, "8 h" to 8, "12 h" to 12, "24 h" to 24), limit) { hub.setLimit(it) }
    }
    if (DiscordDirect.included) Panel(tr("Botón en los ajustes rápidos")) {
        val context = LocalContext.current
        val offer = android.os.Build.VERSION.SDK_INT >= 33
        Note(tr("Detén la partida o vuelve al último juego desde el panel que se desliza desde arriba, sin abrir la app.") + if (offer) "" else tr(" Para añadirlo, edita ese panel y arrastra LinkPulse."))
        if (offer) LineButton({ PlayTile.offer(context) }, Modifier.fillMaxWidth()) { Text(tr("Añadir el botón")) }
    }
}

@Composable
internal fun Toggle(text: String, on: Boolean, set: (Boolean) -> Unit) = Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(on, role = Role.Switch, onValueChange = set), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
    Text(text, Modifier.weight(1f)); Switch(on, null)
}

@Composable
private fun PcPanel(hub: Hub) {
    val connection by hub.pc.connection.collectAsStateWithLifecycle()
    val name by hub.pc.pcName.collectAsStateWithLifecycle()
    var pasting by rememberSaveable { mutableStateOf(false) }
    var forgetting by remember { mutableStateOf(false) }
    val accept: (String) -> Unit = { t -> PairingLink.parse(t.trim())?.let { hub.pairing.value = Pairing(it) } ?: run { hub.message.value = tr("Ese código no es de LinkPulse.") } }
    val scan = rememberLauncherForActivityResult(ScanContract()) { r -> r.contents?.let(accept) }
    Panel(tr("Conexión")) {
        Note(when (connection) {
            PcConnection.UNPAIRED -> tr("En el PC, abre Configuración > Móvil, activa el control y pulsa «Vincular móvil». Después escanea el código.")
            PcConnection.CONNECTED -> tr("Conectado a {0}.", name)
            PcConnection.REJECTED -> tr("{0} ya no reconoce este móvil. Vincúlalo otra vez.", name)
            PcConnection.SEARCHING -> tr("Buscando {0}. Debe estar encendido, con la app abierta y en la misma red Wi-Fi.", name)
        })
        MainButton({ scan.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setPrompt(tr("Apunta al código que muestra el PC")).setBeepEnabled(false).setOrientationLocked(false)) }, Modifier.fillMaxWidth()) { Text(tr("Escanear código")) }
        LineButton({ pasting = true }, Modifier.fillMaxWidth()) { Text(tr("Pegar enlace")) }
        if (connection != PcConnection.UNPAIRED) TextButton({ forgetting = true }) { Text(tr("Olvidar este PC"), color = MaterialTheme.colorScheme.error) }
    }
    if (forgetting) Confirm(tr("¿Olvidar {0}?", name), tr("Para volver a usar el móvil como mando tendrás que escanear otra vez el código."), tr("Olvidar"), { forgetting = false }) { hub.pc.unpair() }
    if (pasting) {
        var pasted by rememberSaveable { mutableStateOf("") }
        AlertDialog({ pasting = false }, confirmButton = { TextButton(onClick = { pasting = false; accept(pasted) }, enabled = pasted.isNotBlank()) { Text(tr("Vincular")) } }, dismissButton = { TextButton({ pasting = false }) { Text(tr("Cancelar")) } },
            title = { Text(tr("Pegar enlace")) }, text = { OutlinedTextField(pasted, { pasted = it }, label = { Text(tr("Enlace copiado en el PC")) }) })
    }
}

@Composable
private fun DiscordPanels(hub: Hub) {
    val target by hub.target.collectAsStateWithLifecycle()
    val direct by DiscordDirect.state.collectAsStateWithLifecycle()
    val account by hub.account.view.collectAsStateWithLifecycle()
    Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
        AccountPanel(hub)
        if (DiscordDirect.included) Panel(tr("Quién lo muestra")) {
            Column(Modifier.selectableGroup()) {
                Target.entries.forEach { t ->
                    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).selectable(target == t, role = Role.RadioButton) { hub.setTarget(t) }, verticalAlignment = Alignment.CenterVertically) {
                        RadioButton(target == t, null); Spacer(Modifier.width(10.dp)); Text(t.label)
                    }
                }
            }
            Note(tr("Automático usa el PC cuando está conectado y este móvil cuando no."))
        }
        ProfilesPanel(hub)
        FriendPanel(hub)
        Panel(tr("En este móvil")) {
            Note(when (direct) {
                DiscordDirect.State.NO_SDK -> tr("Esta versión no incluye el componente oficial de Discord, así que solo puede mostrar tu juego a través del PC. Sin PC guarda el tiempo jugado.")
                DiscordDirect.State.NO_DISCORD -> tr("Conecta tu cuenta de Discord para mostrar tu juego sin el PC.")
                else -> if (account.state == DiscordAccount.State.IN) tr("Publica con tu cuenta conectada. Mientras juegas mantiene la conexión, también con la pantalla apagada, y eso gasta algo más de batería. Estado: {0}.", phoneStatus(direct).replaceFirstChar(Char::lowercase)) else tr("Usa la sesión de tu app de Discord. No pide contraseña. Estado: {0}.", phoneStatus(direct).replaceFirstChar(Char::lowercase))
            }, if (direct == DiscordDirect.State.NO_SDK || direct == DiscordDirect.State.NO_DISCORD) LocalSkin.current.warn else MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun CatalogPanel(hub: Hub) = Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
    Panel(tr("Catálogo")) {
        val games by hub.games.collectAsStateWithLifecycle()
        val note by hub.catalogNote.collectAsStateWithLifecycle()
        Note(tr("{0} juegos. La app busca sola los nuevos en la web de Nintendo, dos veces al día.", count(games?.size ?: 0)))
        note?.let { Note(it, MaterialTheme.colorScheme.onSurface) }
        val going by hub.covers.state.collectAsStateWithLifecycle()
        var choosing by rememberSaveable { mutableStateOf(false) }
        LineButton({ choosing = true }, Modifier.fillMaxWidth(), enabled = games != null) { Text(tr("Actualizar el catálogo")) }
        val motion = LocalSkin.current.motion
        var last by remember { mutableStateOf(going) }
        going?.let { last = it }
        AnimatedVisibility(going != null, enter = if (motion) expandVertically(tween(240)) + fadeIn(tween(240)) else EnterTransition.None, exit = if (motion) shrinkVertically(tween(200)) + fadeOut(tween(120)) else ExitTransition.None) {
            last?.let { s ->
                val part by animateFloatAsState(s.done.toFloat() / s.total, if (motion) tween(300) else snap(), label = "portadas")
                Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Note(coverNote(s), MaterialTheme.colorScheme.onSurface)
                    LinearProgressIndicator({ part }, Modifier.fillMaxWidth(), color = LocalSkin.current.accent, trackColor = MaterialTheme.colorScheme.surfaceVariant, drawStopIndicator = {})
                    LineButton({ hub.covers.stop() }, Modifier.fillMaxWidth()) { Text(tr("Detener la descarga")) }
                }
            }
        }
        // Sin permiso la descarga funciona igual, pero no se ve cómo va fuera de la app.
        val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {}
        if (choosing) UpdateDialog(hub, { if (android.os.Build.VERSION.SDK_INT >= 33) ask.launch(android.Manifest.permission.POST_NOTIFICATIONS) }) { choosing = false }
    }
    Panel(tr("Portadas guardadas")) {
        var size by remember { mutableStateOf<Long?>(null) }
        val going by hub.covers.state.collectAsStateWithLifecycle()
        val all = hub.store.allCovers
        var sure by remember { mutableStateOf(false) }
        LaunchedEffect(going == null, (going?.done ?: 0) / 500) { size = withContext(Dispatchers.IO) { hub.coversSize() } }
        val megas = (size ?: 0) / 1048576
        Note(if (hub.store.anyCovers) tr("Ocupan {0} MB.", megas) + (if (all) " " + tr("Las de todo el catálogo se guardan para siempre.") else "") else tr("Las que ves se guardan en este móvil para que carguen antes y se vean sin Internet. Ocupan {0} MB de 400 como máximo.", megas))
        fun clear() { hub.scope.launch { hub.clearCovers(); size = 0 } }
        if (sure) Confirm(tr("¿Borrar todas las portadas?"), tr("Se quitan las de todo el catálogo. Para verlas sin Internet tendrás que descargarlas otra vez."), tr("Borrar"), { sure = false }) { clear() }
        LineButton({ if (hub.store.anyCovers) sure = true else clear() }, Modifier.fillMaxWidth(), enabled = (size ?: 0) > 0) { Text(tr("Borrar las portadas guardadas")) }
    }
}

/** Rápida, como siempre, o completa: con las portadas de todo el catálogo guardadas en el móvil. */
@Composable
private fun UpdateDialog(hub: Hub, askNotifications: () -> Unit, close: () -> Unit) {
    var missing by remember { mutableStateOf<Int?>(null) }
    LaunchedEffect(Unit) { missing = hub.covers.missing() }
    val room = missing?.let { hub.covers.free() - AllCovers.RESERVE > it * AllCovers.KEPT * 1024L } ?: false
    AlertDialog(close, confirmButton = { TextButton(close) { Text(tr("Cancelar"), color = MaterialTheme.colorScheme.onSurface) } }, title = { Text(tr("Actualizar el catálogo")) }, text = {
        Column(Modifier.verticalScroll(rememberScrollState()), Arrangement.spacedBy(12.dp)) {
            Option(tr("Rápida"), tr("Busca juegos nuevos. Las portadas se cargan por Internet la primera vez que las ves."), true) { close(); hub.checkCatalog(force = true) }
            val n = missing
            Option(tr("Completa, con todas las portadas"), when {
                n == null -> tr("Comprobando…")
                n < 30 -> tr("Ya tienes todas las portadas guardadas. Descarga solo las de los juegos nuevos.")
                !room -> tr("No hay espacio: hacen falta unos {0} libres.", size(n * AllCovers.KEPT / 1024 + 300))
                else -> tr("Guarda para siempre en este móvil las {0} portadas que faltan: cargan antes y se ven sin Internet. Descarga unos {1} y ocupa unos {2}. Tarda varios minutos y puedes seguir usando el móvil.", count(n), size(n * AllCovers.DOWN / 1024), size(n * AllCovers.KEPT / 1024))
            } + if (n != null && n >= 30 && room && hub.covers.metered) " " + tr("Ahora estás usando datos móviles.") else "", n != null && (n < 30 || room)) { close(); if ((n ?: 0) >= 30) askNotifications(); hub.updateAll() }
        }
    })
}

private fun size(megas: Int) = if (megas >= 1000) String.format(Spoken, "%.1f GB", megas / 1024.0) else "${megas.coerceAtLeast(1)} MB"

@Composable
private fun Option(name: String, text: String, enabled: Boolean, click: () -> Unit) = Surface(click, Modifier.fillMaxWidth(), enabled, round(14.dp), Color.Transparent, border = BorderStroke(1.dp, MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = .45f))) {
    Column(Modifier.padding(16.dp), Arrangement.spacedBy(4.dp)) { Text(name, fontWeight = FontWeight.SemiBold, color = MaterialTheme.colorScheme.onSurface); Note(text) }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun <T> Options(title: String, all: List<Pair<String, T>>, current: T, set: (T) -> Unit) {
    Text(title, fontSize = 14.sp, fontWeight = FontWeight.Medium)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { all.forEach { (label, value) -> Chip(value == current, { set(value) }, { Text(label) }) } }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun Swatches(title: String, all: List<Swatch>, current: String, set: (String) -> Unit) {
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
    Panel(tr("Tema y color")) {
        Options(tr("Modo"), Tone.entries.map { it.label to it }, look.tone) { hub.setLook(look.copy(tone = it)) }
        Swatches(tr("Colores"), Swatch.all.filter { !it.fromGames }, look.color) { hub.setLook(look.copy(color = it)) }
        Swatches(tr("Inspirados en videojuegos"), Swatch.all.filter { it.fromGames }, look.color) { hub.setLook(look.copy(color = it)) }
        Options(tr("Automático o a tu gusto"), listOf(tr("Color del juego") to Swatch.OF_GAME, tr("A tu gusto") to Swatch.CUSTOM), look.color) { hub.setLook(look.copy(color = it)) }
        Note(when (look.color) { Swatch.OF_GAME -> tr("Cambia solo con la portada del juego que elijas."); Swatch.CUSTOM -> tr("Mueve el tono hasta que te guste."); else -> tr("Elegido: {0}.", Swatch.find(look.color).name) })
        if (look.color == Swatch.CUSTOM) Column {
            Box(Modifier.fillMaxWidth().padding(horizontal = 10.dp).height(8.dp).background(Brush.horizontalGradient((0..6).map { Rgb.hsv(it * 60.0 % 360, 0.78, 0.92).color() }), RoundedCornerShape(4.dp)))
            var hue by remember { mutableFloatStateOf(look.hue.toFloat()) }
            Slider(hue, { hue = it }, Modifier.semantics { contentDescription = tr("Tono del color") }, valueRange = 0f..359f, onValueChangeFinished = { hub.setLook(look.copy(hue = hue.toInt())) })
        }
    }
    ThemesPanel(hub, look)
    Panel(tr("Fondo, portadas y movimiento")) {
        Options(tr("Fondo"), Backdrop.entries.map { it.label to it }, look.backdrop) { hub.setLook(look.copy(backdrop = it)) }
        Options(tr("Portadas de la lista"), CoverScale.entries.map { it.label to it }, look.covers) { hub.setLook(look.copy(covers = it)) }
        Toggle(tr("Animaciones"), look.motion) { hub.setLook(look.copy(motion = it)) }
        if (look.motion) Options(tr("Ritmo"), Pace.entries.map { it.label to it }, look.pace) { hub.setLook(look.copy(pace = it)) }
    }
    Panel(tr("Detalles")) {
        Options(tr("Esquinas"), Corners.entries.map { it.label to it }, look.corners) { hub.setLook(look.copy(corners = it)) }
        Options(tr("Paneles"), Glass.entries.map { it.label to it }, look.glass) { hub.setLook(look.copy(glass = it)) }
        val activity = androidx.activity.compose.LocalActivity.current
        Options(tr("Tamaño del texto"), TextSize.entries.map { it.label to it }, look.text) { hub.setLook(look.copy(text = it)); activity?.recreate() }
        Note(tr("Se suma al tamaño de letra de tu móvil."))
    }
    IconPanel(hub)
    Panel(tr("Página de Inicio")) {
        var arranging by rememberSaveable { mutableStateOf(false) }
        Note(tr("Elige qué bloques se ven y en qué orden."))
        LineButton({ arranging = true }, Modifier.fillMaxWidth()) { Text(tr("Personalizar Inicio")) }
        if (arranging) HomeSheet(hub) { arranging = false }
    }
}

/** De 2027-03-05 a 05/03/2027. */
/** Con el mes en letra: 07/01 se lee distinto en cada país. */
internal fun day(iso: String) = runCatching { LocalDate.parse(iso).format(java.time.format.DateTimeFormatter.ofPattern("d MMM yyyy", Spoken)) }.getOrDefault(iso)

@Composable
internal fun Panel(title: String, modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) = Surface(modifier, round(16.dp), MaterialTheme.colorScheme.surfaceContainer) {
    Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(10.dp)) { Text(title, Modifier.semantics { heading() }, fontSize = 17.sp, fontWeight = FontWeight.SemiBold); content() }
}

/** Siempre pide confirmación: un enlace abierto por accidente no debe vincular nada. */
@Composable
private fun PairDialog(p: Pairing, accept: () -> Unit, close: () -> Unit) = AlertDialog({ if (!p.working) close() }, title = { Text(tr("¿Vincular con {0}?", p.link.name)) },
    text = { if (p.working) LinearProgressIndicator(Modifier.fillMaxWidth()) else Text(p.error ?: tr("Podrás elegir en este móvil el juego que ese PC muestra en Discord."), Modifier.verticalScroll(rememberScrollState())) },
    confirmButton = { TextButton(accept, enabled = !p.working && p.error == null) { Text(tr("Vincular")) } },
    dismissButton = { TextButton(close, enabled = !p.working) { Text(if (p.error == null) tr("Cancelar") else tr("Cerrar")) } })
