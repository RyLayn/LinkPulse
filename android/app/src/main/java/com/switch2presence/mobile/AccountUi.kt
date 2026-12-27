package com.switch2presence.mobile

import androidx.compose.animation.*
import androidx.compose.animation.core.*
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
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
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import coil3.compose.AsyncImage
import kotlinx.coroutines.delay

private val Blurple = Color(0xFF5865F2)

/** Botón azul de Discord. Un destello lo cruza una vez al aparecer. */
@Composable
fun DiscordButton(text: String, modifier: Modifier = Modifier, enabled: Boolean = true, onClick: () -> Unit) {
    val motion = LocalSkin.current.motion
    val shine = remember { Animatable(0f) }
    if (motion) LaunchedEffect(Unit) { delay(500); shine.animateTo(1f, tween(900, easing = FastOutSlowInEasing)) }
    val shape = RoundedCornerShape(14.dp)
    Row(modifier.heightIn(min = 52.dp).then(if (enabled) Modifier.press(onClick = onClick) else Modifier.graphicsLayer { alpha = 0.55f }).clip(shape).background(Blurple).drawWithContent {
        drawContent()
        val x = shine.value
        if (x > 0f && x < 1f) {
            val w = 90.dp.toPx(); val at = -w + (size.width + 2 * w) * x
            drawRect(Brush.linearGradient(listOf(Color.Transparent, Color.White.copy(alpha = 0.35f), Color.Transparent), Offset(at, 0f), Offset(at + w, size.height * 0.6f)))
        }
    }.padding(horizontal = 20.dp, vertical = 12.dp), Arrangement.Center, Alignment.CenterVertically) {
        Icon(painterResource(R.drawable.ic_discord), null, Modifier.size(24.dp), tint = Color.White)
        Spacer(Modifier.width(12.dp))
        Text(text, color = Color.White, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
    }
}

@Composable
fun AccountPanel(hub: Hub) {
    if (!DiscordDirect.included) return
    val v by hub.account.view.collectAsStateWithLifecycle()
    val motion = LocalSkin.current.motion
    val colors = MaterialTheme.colorScheme
    var explain by rememberSaveable { mutableStateOf(false) }
    var leaving by rememberSaveable { mutableStateOf(false) }
    val context = LocalContext.current
    Surface(shape = RoundedCornerShape(16.dp), color = colors.surfaceContainer) {
        AnimatedContent(v.state, Modifier.fillMaxWidth().padding(16.dp), { if (motion) (fadeIn(tween(260, 80)) + scaleIn(tween(320, 80), 0.94f)) togetherWith fadeOut(tween(120)) else still }, label = "cuenta") { state ->
            when (state) {
                DiscordAccount.State.WORKING -> Row(Modifier.heightIn(min = 60.dp), Arrangement.spacedBy(16.dp), Alignment.CenterVertically) { CircularProgressIndicator(Modifier.size(28.dp), color = Blurple, strokeWidth = 3.dp); Text(tr("Guardando el permiso…")) }
                DiscordAccount.State.IN -> Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Row(horizontalArrangement = Arrangement.spacedBy(14.dp), verticalAlignment = Alignment.CenterVertically) {
                        Face(v)
                        Column(Modifier.weight(1f)) {
                            Text(v.name ?: tr("Tu cuenta de Discord"), fontSize = 17.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(tr("Cuenta conectada. No hace falta la app de Discord."), color = colors.onSurfaceVariant, fontSize = 14.sp, lineHeight = 20.sp)
                        }
                    }
                    OutlinedButton({ leaving = true }, Modifier.fillMaxWidth(), colors = ButtonDefaults.outlinedButtonColors(contentColor = colors.onSurface)) { Text(tr("Desconectar")) }
                }
                else -> Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    val expired = state == DiscordAccount.State.EXPIRED
                    Text(if (expired) tr("Vuelve a conectar tu cuenta") else tr("Muestra tu juego sin abrir Discord"), Modifier.semantics { heading() }, fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
                    Text(if (expired) tr("El permiso caducó o lo retiraste en Discord.") else tr("Conecta tu cuenta una vez y LinkPulse publicará tu juego aunque no tengas Discord instalado."), color = colors.onSurfaceVariant, fontSize = 14.sp, lineHeight = 20.sp)
                    v.error?.let { Text(it, color = LocalSkin.current.warn, fontSize = 14.sp, lineHeight = 20.sp) }
                    DiscordButton(if (expired) tr("Volver a conectar") else tr("Conectar con Discord"), Modifier.fillMaxWidth()) { explain = true }
                    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally), Alignment.CenterVertically) {
                        Icon(painterResource(R.drawable.ic_lock), null, Modifier.size(15.dp), tint = LocalSkin.current.good)
                        Text(tr("LinkPulse nunca ve tu contraseña"), color = colors.onSurfaceVariant, fontSize = 13.sp)
                    }
                }
            }
        }
    }
    if (explain) Explain({ explain = false }) { explain = false; hub.account.open(context) }
    if (leaving) AlertDialog({ leaving = false }, title = { Text(tr("¿Desconectar tu cuenta?")) }, text = { Text(tr("Se borrará el permiso guardado en este móvil y se pedirá a Discord que lo anule.")) },
        confirmButton = { TextButton({ leaving = false; hub.account.signOut { ok -> if (!ok) hub.message.value = tr("Permiso borrado del móvil. Discord no confirmó la anulación: puedes quitarlo en Discord, en Aplicaciones autorizadas.") } }) { Text(tr("Desconectar")) } },
        dismissButton = { TextButton({ leaving = false }) { Text(tr("Cancelar"), color = MaterialTheme.colorScheme.onSurface) } })
}

/** Foto con un anillo que se dibuja al conectar. */
@Composable
private fun Face(v: DiscordAccount.View) {
    val good = LocalSkin.current.good
    val motion = LocalSkin.current.motion
    val ring = remember { Animatable(if (motion) 0f else 1f) }
    LaunchedEffect(Unit) { ring.animateTo(1f, tween(700, 150, FastOutSlowInEasing)) }
    Box(Modifier.size(56.dp).drawWithContent { drawContent(); drawArc(good, -90f, 360f * ring.value, false, Offset(1.5.dp.toPx(), 1.5.dp.toPx()), androidx.compose.ui.geometry.Size(size.width - 3.dp.toPx(), size.height - 3.dp.toPx()), style = Stroke(2.5.dp.toPx(), cap = StrokeCap.Round)) }, Alignment.Center) {
        Box(Modifier.size(44.dp).clip(CircleShape).background(MaterialTheme.colorScheme.surfaceContainerHigh), Alignment.Center) {
            Text(v.name?.take(1)?.uppercase().orEmpty(), fontWeight = FontWeight.Bold)
            if (v.avatar != null) AsyncImage(v.avatar, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun Explain(close: () -> Unit, go: () -> Unit) {
    val motion = LocalSkin.current.motion
    val colors = MaterialTheme.colorScheme
    ModalBottomSheet(close, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true), containerColor = colors.surfaceContainer) {
        Column(Modifier.verticalScroll(rememberScrollState()).padding(horizontal = 24.dp).padding(bottom = 24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Box(Modifier.size(60.dp).border(1.dp, colors.outlineVariant, RoundedCornerShape(18.dp)), Alignment.Center) { Icon(painterResource(R.drawable.ic_games), null, Modifier.size(32.dp), tint = LocalSkin.current.accent) }
                repeat(3) { Signal(it, motion) }
                Box(Modifier.size(60.dp).background(Blurple, RoundedCornerShape(18.dp)), Alignment.Center) { Icon(painterResource(R.drawable.ic_discord), null, Modifier.size(34.dp), tint = Color.White) }
            }
            Text(tr("Conecta tu cuenta de Discord"), Modifier.padding(top = 16.dp).semantics { heading() }, fontSize = 21.sp, lineHeight = 27.sp, fontWeight = FontWeight.Bold, textAlign = TextAlign.Center)
            Text(tr("Tu juego se verá en tu perfil sin la app de Discord."), Modifier.padding(top = 4.dp, bottom = 18.dp), color = colors.onSurfaceVariant, fontSize = 14.sp, textAlign = TextAlign.Center)
            Fact(0, motion, R.drawable.ic_lock, tr("No vemos tu contraseña"), tr("La escribes en la página oficial de Discord, que se abre aquí mismo. LinkPulse no la lee ni la guarda."))
            Fact(1, motion, R.drawable.ic_phone, tr("No recogemos tus datos"), tr("LinkPulse no tiene servidores. El permiso se guarda cifrado en este móvil y solo se usa para hablar con Discord."))
            Fact(2, motion, R.drawable.ic_games, tr("Solo para mostrar tu juego"), tr("No puede leer ni enviar mensajes. Discord incluye en el permiso gestionar amigos, bloqueados e invitaciones a juegos, y no deja separarlo; LinkPulse no usa nada de eso."))
            Fact(3, motion, R.drawable.ic_undo, tr("Puedes quitarlo cuando quieras"), tr("Con «Desconectar» en LinkPulse, o en Discord, dentro de Aplicaciones autorizadas."))
            DiscordButton(tr("Continuar en Discord"), Modifier.padding(top = 6.dp).fillMaxWidth(), onClick = go)
            TextButton(close, Modifier.padding(top = 4.dp)) { Text(tr("Ahora no"), color = colors.onSurface) }
        }
    }
}

/** Punto que se enciende unas pocas veces, como una señal que viaja. */
@Composable
private fun Signal(index: Int, motion: Boolean) {
    val a = remember { Animatable(if (motion) 0.3f else 1f) }
    if (motion) LaunchedEffect(Unit) { delay(350L + 170 * index); repeat(4) { a.animateTo(1f, tween(400)); a.animateTo(0.3f, tween(400)) }; a.animateTo(1f, tween(300)) }
    Box(Modifier.size(8.dp).graphicsLayer { alpha = a.value }.background(LocalSkin.current.accent, CircleShape))
}

@Composable
private fun Fact(index: Int, motion: Boolean, icon: Int, title: String, text: String) {
    val t = remember { Animatable(if (motion) 0f else 1f) }
    if (motion) LaunchedEffect(Unit) { delay(180L + 70 * index); t.animateTo(1f, tween(320, easing = FastOutSlowInEasing)) }
    Row(Modifier.fillMaxWidth().graphicsLayer { alpha = t.value; translationY = (1 - t.value) * 18.dp.toPx() }.padding(bottom = 14.dp), Arrangement.spacedBy(14.dp)) {
        Box(Modifier.size(40.dp).background(MaterialTheme.colorScheme.surfaceContainerHigh, RoundedCornerShape(12.dp)), Alignment.Center) { Icon(painterResource(icon), null, Modifier.size(21.dp), tint = MaterialTheme.colorScheme.primary) }
        Column(Modifier.weight(1f)) {
            Text(title, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
            Text(text, color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = 13.sp, lineHeight = 18.sp)
        }
    }
}
