package com.switch2presence.mobile

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyItemScope
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import java.text.DateFormat
import java.time.Instant
import java.time.LocalDate
import java.time.YearMonth
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.TextStyle
import java.util.Date

@Composable
fun History(hub: Hub, play: (Game) -> Unit, see: (Game) -> Unit) {
    val cards by hub.cards.collectAsStateWithLifecycle()
    val pcName by hub.pc.pcName.collectAsStateWithLifecycle()
    var wanted by rememberSaveable { mutableStateOf(CardState.NONE) }
    val record by hub.record.collectAsStateWithLifecycle()
    var byGame by rememberSaveable { mutableStateOf(hub.store.historyByGame) }
    var spread by rememberSaveable { mutableStateOf(emptyList<String>()) }
    val days = remember { mutableStateMapOf<String, List<PlayDay>>() }
    var clearing by rememberSaveable { mutableStateOf(false) }
    var open by remember { mutableStateOf<Session?>(null) }
    val r = record ?: return
    // También al llegar partidas nuevas: lo que está a la vista se pone al día.
    LaunchedEffect(r, spread) { spread.forEach { days[it] = hub.daysOf(it) } }
    fun choose(games: Boolean) { byGame = games; hub.store.historyByGame = games }
    val zone = ZoneId.systemDefault()
    val byDay = remember(r, zone) { r.sessions.groupBy { Instant.ofEpochSecond(it.start).atZone(zone).toLocalDate() }.toList() }
    LazyColumn(Modifier.fillMaxHeight().widthIn(max = 840.dp), contentPadding = PaddingValues(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        item {
            Row(Modifier.fillMaxWidth(), Arrangement.SpaceBetween, Alignment.CenterVertically) {
                Title(tr("Historial"))
                if (r.count > 0) IconButton({ clearing = true }, Modifier.offset(x = 12.dp)) { Icon(painterResource(R.drawable.ic_delete), tr("Borrar todo el historial"), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            }
        }
        item { Note(if (r.fromPc || hub.store.shared) tr("Partidas del PC y de este móvil.") else if (pcName != null) tr("Partidas de este móvil. Las del PC aparecen al conectarlo.") else tr("Partidas de este móvil.")) }
        if (r.sessions.isEmpty() && cards.isEmpty()) { item { Note(tr("Todavía no hay partidas. Cuando detengas o cambies de juego, aparecerán aquí.")) }; return@LazyColumn }
        item { Summary(r, Modifier.enter(1)) }
        item { Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { Chip(!byGame, { choose(false) }, { Text(tr("Partidas")) }); Chip(byGame, { choose(true) }, { Text(tr("Por juego")) }) } }
        if (byGame) {
          val fits = { id: String -> wanted == CardState.NONE || cards[id]?.state == wanted }
          val played = r.top.mapTo(HashSet()) { it.game.id }
          val top = r.top.filter { fits(it.game.id) }
          val others = cards.values.filter { it.game.id !in played && fits(it.game.id) }.sortedBy { it.game.searchKey }
          item(key = "estados") { LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { items(CardState.entries) { s -> Chip(wanted == s, { wanted = s }, { Text(if (s == CardState.NONE) tr("Todos") else s.label) }) } } }
          if (top.isEmpty() && others.isEmpty()) item { Note(tr("Ningún juego marcado así. Abre la ficha de un juego para marcarlo.")) }
          top.forEach { t ->
            val id = t.game.id
            // Un PC antiguo solo manda el total de cada juego.
            val opens = !r.fromPc
            val shown = opens && id in spread
            item(key = id) {
                val turn by animateFloatAsState(if (shown) 270f else 90f, if (LocalSkin.current.motion) tween(220) else snap(), label = "flecha")
                Line(t.game, if (t.sessions == 1) tr("1 partida") else tr("{0} partidas", count(t.sessions)), duration(t.seconds),
                    slide().press(if (!opens) tr("Ver la ficha") else if (shown) tr("Ocultar los días") else tr("Ver los días")) { if (!opens) see(t.game) else if (shown) spread = spread - id else spread = spread + id },
                    if (opens) { { Icon(painterResource(R.drawable.ic_next), null, Modifier.size(20.dp).graphicsLayer { rotationZ = turn }, tint = MaterialTheme.colorScheme.onSurfaceVariant) } } else null) {
                    Badge(cards[id])
                    Bar(t.seconds.toFloat() / r.top[0].seconds.coerceAtLeast(1), 4.dp)
                }
            }
            if (shown) days[id]?.let { list -> spreadDays(id, list) { see(t.game) } }
          }
          items(others, key = { it.game.id }) { c -> Line(c.game, tr("Sin partidas todavía"), "", slide().press(tr("Ver la ficha")) { see(c.game) }) { Badge(c) } }
        } else {
            var row = 0
            byDay.forEach { (day, list) ->
                item(key = "dia $day") { Head(dayName(day), if (r.fromPc) "" else duration(list.sumOf { it.seconds }), slide().padding(top = 6.dp)) }
                val first = row
                itemsIndexed(list, key = { i, s -> s.key(first + i) }) { _, s ->
                    // Un PC antiguo no dice a qué hora acabó.
                    Line(s.game, if (r.fromPc) hour(s.start) else hours(s.start, s.end), duration(s.seconds), slide().press(tr("Ver partida")) { open = s })
                }
                row += list.size
            }
        }
    }
    if (clearing) Confirm(tr("¿Borrar todo el historial?"), (if (r.count == 1) tr("1 partida") else tr("{0} partidas", count(r.count))) + ", " + tr("{0} en total.", duration(r.total)) + " " + tr("Tus fichas (estado, estrellas y comentario) se conservan. No se puede deshacer.") +
        if (pcName == null) "" else if (hub.store.shared) tr(" También se borrará en el PC.") else tr(" Lo que haya en el PC seguirá allí."), tr("Borrar todo"), { clearing = false }) { spread = emptyList(); hub.forgetAll() }
    open?.let { s -> SessionSheet(hub, s, play, { open = null; see(it) }) { open = null } }
}

@Composable
private fun Badge(c: Card?) { c?.line?.ifEmpty { null }?.let { Text(it, color = MaterialTheme.colorScheme.primary, fontSize = 13.sp, maxLines = 1) } }

/** Las filas se apartan al abrir o cerrar un juego, salvo con las animaciones quitadas. */
@Composable
private fun LazyItemScope.slide(): Modifier = if (LocalSkin.current.motion) Modifier.animateItem() else Modifier

/** Los días de un juego, con un título por mes si hay más de uno. */
private fun LazyListScope.spreadDays(id: String, days: List<PlayDay>, see: () -> Unit) {
    val max = days.maxOfOrNull { it.seconds }?.coerceAtLeast(1) ?: return
    val months = days.groupBy { YearMonth.from(it.day) }
    item(key = "$id ficha") { TextButton(see, slide().padding(start = 12.dp)) { Text(tr("Ficha del juego")) } }
    months.forEach { (month, list) ->
        if (months.size > 1) item(key = "$id $month") { Head(month.format(DateTimeFormatter.ofPattern("LLLL yyyy", Spoken)).first(), duration(list.sumOf { it.seconds }), slide().padding(start = 24.dp), small = true) }
        items(list, key = { "$id ${it.day}" }) { d ->
            Row(slide().padding(start = 24.dp).semantics(mergeDescendants = true) {}, Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
                Box(Modifier.size(10.dp).background(LocalSkin.current.accent, CircleShape))
                Column(Modifier.weight(1f)) {
                    Text(dayName(d.day), fontSize = 15.sp)
                    Note((if (d.sessions == 1) tr("1 partida") else tr("{0} partidas", count(d.sessions))) + ", " + hours(d.from, d.to))
                    Bar(d.seconds.toFloat() / max, 3.dp)
                }
                Text(duration(d.seconds), Modifier.widthIn(min = 74.dp), fontSize = 14.sp, maxLines = 1, textAlign = TextAlign.End)
            }
        }
    }
}

@Composable
private fun Head(text: String, time: String, modifier: Modifier, small: Boolean = false) = Row(modifier.fillMaxWidth().semantics(mergeDescendants = true) { heading() }, Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
    Text(text, Modifier.weight(1f), fontSize = if (small) 14.sp else 16.sp, fontWeight = FontWeight.SemiBold)
    Note(time)
}

@Composable
private fun Bar(part: Float, height: Dp) = Box(Modifier.padding(top = 6.dp).fillMaxWidth().height(height).background(MaterialTheme.colorScheme.surfaceVariant, CircleShape)) {
    Box(Modifier.fillMaxWidth(part.coerceIn(0.01f, 1f)).fillMaxHeight().background(LocalSkin.current.accent, CircleShape))
}

private fun String.first() = replaceFirstChar { it.titlecase(Spoken) }
private fun dayName(day: LocalDate): String { val today = LocalDate.now(); return if (day == today) tr("Hoy") else if (day == today.minusDays(1)) tr("Ayer") else day.format(DateTimeFormatter.ofPattern("EEEE d MMM yyyy", Spoken)).first() }
private fun hour(seconds: Long) = DateFormat.getTimeInstance(DateFormat.SHORT, Spoken).format(Date(seconds * 1000))
private fun hours(from: Long, to: Long) = tr("de {0} a {1}", hour(from), hour(to))
private fun moment(seconds: Long) = DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT, Spoken).format(Date(seconds * 1000))

@Composable
private fun Line(game: Game, note: String, time: String, modifier: Modifier, end: (@Composable () -> Unit)? = null, extra: @Composable () -> Unit = {}) = Row(modifier, verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
    Cover(game, Modifier.size(56.dp))
    Column(Modifier.weight(1f)) {
        Text(game.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.Medium)
        Note(note)
        extra()
    }
    Text(time, Modifier.widthIn(min = 84.dp), fontSize = 14.sp, maxLines = 1, textAlign = TextAlign.End) // Mismo ancho siempre: las barras se comparan entre filas.
    end?.invoke()
}

@Composable
internal fun Summary(r: HistoryData, modifier: Modifier) = Surface(modifier, shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.surfaceContainer) {
    BoxWithConstraints {
        val wide = maxWidth >= 560.dp
        val figures = @Composable { m: Modifier ->
            Column(m, Arrangement.spacedBy(12.dp)) {
                Row { Figure(tr("Tiempo total"), duration(r.total)); Figure(tr("Últimos 7 días"), duration(r.days.sum())) }
                Row { Figure(tr("Partidas"), count(r.count)); Figure(tr("Juegos"), count(r.games)) }
            }
        }
        if (wide) Row(Modifier.fillMaxWidth().padding(20.dp), Arrangement.spacedBy(24.dp), Alignment.CenterVertically) { figures(Modifier.weight(1f)); Week(r.days, Modifier.weight(1f)) }
        else Column(Modifier.fillMaxWidth().padding(16.dp), Arrangement.spacedBy(18.dp)) { figures(Modifier); Week(r.days, Modifier.fillMaxWidth()) }
    }
}

@Composable
internal fun RowScope.Figure(label: String, value: String) = Column(Modifier.weight(1f)) { Note(label); Text(value, fontSize = 20.sp, fontWeight = FontWeight.SemiBold, maxLines = 2) }

/** Una barra por día, con su valor encima; la de hoy, al final. */
@Composable
internal fun Week(days: List<Long>, modifier: Modifier) {
    val today = LocalDate.now()
    val max = days.max().coerceAtLeast(1)
    val names = days.indices.map { today.minusDays((days.size - 1 - it).toLong()).dayOfWeek }
    val spoken = tr("Últimos 7 días: ") + days.indices.joinToString { names[it].getDisplayName(TextStyle.FULL, Spoken) + " " + duration(days[it]) }
    var grown by rememberSaveable { mutableStateOf(false) }
    LaunchedEffect(Unit) { grown = true }
    Row(modifier.clearAndSetSemantics { contentDescription = spoken }, verticalAlignment = Alignment.Bottom) {
        days.forEachIndexed { i, s ->
            val now = i == days.lastIndex
            // Con la letra muy grande, «45 min» no cabría sobre su barra.
            val small = (11f * LocalDensity.current.fontScale.coerceAtMost(1.15f) / LocalDensity.current.fontScale).sp
            val part by animateFloatAsState(if (grown) 1f else 0f, if (LocalSkin.current.motion) tween(380, 35 * i) else snap(), label = "barra")
            Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                Text(if (s > 0) brief(s) else "", fontSize = small, lineHeight = 14.sp, maxLines = 1, softWrap = false)
                Spacer(Modifier.height(3.dp))
                Box(Modifier.width(24.dp).height(if (s > 0) (64f * s / max * part).coerceAtLeast(4f).dp else 2.dp).clip(RoundedCornerShape(topStart = 4.dp, topEnd = 4.dp)).background(if (s > 0) LocalSkin.current.accent else MaterialTheme.colorScheme.outlineVariant))
                Spacer(Modifier.height(5.dp))
                Text(if (now) tr("Hoy") else names[i].getDisplayName(TextStyle.SHORT, Spoken).trimEnd('.'), fontSize = small * 1.09f, maxLines = 1, softWrap = false, fontWeight = if (now) FontWeight.SemiBold else null, color = if (now) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SessionSheet(hub: Hub, s: Session, play: (Game) -> Unit, see: (Game) -> Unit, close: () -> Unit) = ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp), Arrangement.spacedBy(12.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Cover(s.game, Modifier.size(96.dp))
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { Text(s.game.title, fontSize = 18.sp, fontWeight = FontWeight.SemiBold); Note(moment(s.start)); Note(duration(s.seconds)) }
        }
        MainButton({ close(); play(s.game) }, Modifier.fillMaxWidth()) { Text(tr("Volver a jugar")) }
        FilledTonalButton({ see(s.game) }, Modifier.fillMaxWidth()) { Text(tr("Ficha del juego")) }
        val pcName by hub.pc.pcName.collectAsStateWithLifecycle()
        var sure by remember { mutableStateOf(false) }
        if (s.removable) TextButton({ sure = true }, Modifier.fillMaxWidth()) { Text(tr("Eliminar partida"), color = MaterialTheme.colorScheme.error) }
        if (sure) Confirm(tr("¿Eliminar esta partida?"), tr("{0}, {1}. No se puede deshacer.", s.game.title, duration(s.seconds)) + if (pcName == null) "" else if (hub.store.shared) tr(" También se borrará en el PC.") else if (s.pcId == null) tr(" Si ya se copió al PC, allí seguirá.") else "", tr("Eliminar"), { sure = false }) { close(); hub.forget(s) }
    }
}
