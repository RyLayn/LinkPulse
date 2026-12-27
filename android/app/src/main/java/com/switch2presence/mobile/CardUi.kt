package com.switch2presence.mobile

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle

/** Estado, puntuación y comentario de un juego. Se guarda al momento; el comentario, al cerrar o tras una pausa al escribir. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun CardEditor(hub: Hub, game: Game) {
    val cards by hub.cards.collectAsStateWithLifecycle()
    val card = cards[game.id] ?: Card(game)
    val latest by rememberUpdatedState(card)
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(tr("¿Cómo lo llevas?"), fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) { CardState.entries.forEach { s -> Chip(card.state == s, { hub.saveCard(card.copy(game = game, state = s)) }, { Text(s.label) }, line = true) } }
        Text(tr("Tu puntuación"), fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
        Row(Modifier.offset(x = (-8).dp)) { for (n in 1..5) Star(n, card.rating) { hub.saveCard(card.copy(game = game, rating = if (card.rating == n) 0 else n)) } }
        var note by rememberSaveable(game.id) { mutableStateOf(card.note) }
        var typed by remember { mutableStateOf(false) }
        fun keep() { if (typed) { typed = false; hub.saveCard(latest.copy(game = game, note = note.trim())) } }
        LaunchedEffect(card.note) { if (!typed && note.trim() != card.note) note = card.note } // Pudo cambiar en el PC.
        LaunchedEffect(note) { kotlinx.coroutines.delay(1200); keep() }
        DisposableEffect(Unit) { onDispose { keep() } }
        OutlinedTextField(note, { note = it.take(Card.MAX_NOTE); typed = true }, Modifier.fillMaxWidth(), label = { Text(tr("Comentario (solo lo ves tú)")) }, maxLines = 5)
    }
}

@Composable
private fun Star(n: Int, rating: Int, click: () -> Unit) {
    val lit = n <= rating; val motion = LocalSkin.current.motion
    val tint by animateColorAsState(if (lit) LocalSkin.current.warn else MaterialTheme.colorScheme.outlineVariant, if (motion) tween(180, 40 * n) else snap(), label = "estrella")
    val size by animateFloatAsState(if (lit) 1f else 0.82f, if (motion) spring(Spring.DampingRatioMediumBouncy, Spring.StiffnessMediumLow) else snap(), label = "estrella")
    Box(Modifier.size(48.dp).selectable(rating == n, role = Role.RadioButton, onClick = click), contentAlignment = androidx.compose.ui.Alignment.Center) {
        Icon(painterResource(R.drawable.ic_star), tr("{0} de 5", n), Modifier.size(32.dp).graphicsLayer { scaleX = size; scaleY = size }, tint = tint)
    }
}
