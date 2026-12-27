package com.switch2presence.mobile

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Shader
import android.os.Bundle
import android.os.SystemClock
import android.util.TypedValue
import android.view.View
import android.widget.RemoteViews
import androidx.core.graphics.createBitmap
import coil3.SingletonImageLoader
import coil3.request.ImageRequest
import coil3.request.allowHardware
import coil3.toBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/** Widget opcional de la pantalla de inicio: la partida de este móvil, con su tiempo y sus botones. Lo coloca quien quiera usarlo. */
class PlayWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) = redraw(context)
    override fun onAppWidgetOptionsChanged(context: Context, manager: AppWidgetManager, id: Int, options: Bundle) = redraw(context)

    private fun redraw(context: Context) {
        val pending = goAsync()
        val hub = context.hub
        hub.scope.launch { try { withTimeoutOrNull(8000) { refresh(context, hub) } } finally { pending.finish() } }
    }

    companion object {
        private var kept: Pair<String?, Bitmap>? = null

        /** No hace nada si no hay ningún widget puesto. El Hub se pasa: al crearse refresca el widget, y pedírselo entonces al contexto crearía otro sin fin. */
        suspend fun refresh(context: Context, hub: Hub) {
            val manager = AppWidgetManager.getInstance(context) ?: return
            val ids = manager.getAppWidgetIds(ComponentName(context, PlayWidget::class.java))
            if (ids.isEmpty()) return
            val game = (hub.local.value?.game ?: hub.store.last)
            fun draw(cover: Bitmap?) = ids.forEach { id ->
                // El estado se lee aquí: pudo cambiar mientras se cargaba la portada.
                val size = manager.getAppWidgetOptions(id)
                manager.updateAppWidget(id, views(context, hub, hub.local.value, hub.store.last, cover, size.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH, 250), size.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT, 100)))
            }
            // Los botones y el tiempo cambian al momento; la portada, si hay que descargarla, llega después.
            val ready = kept?.takeIf { it.first == game?.cover }?.second
            draw(ready)
            if (ready != null || game == null) return
            val cover = loadCover(context, game) ?: return
            kept = game.cover to cover
            if ((hub.local.value?.game ?: hub.store.last)?.id == game.id) ids.forEach { manager.partiallyUpdateAppWidget(it, RemoteViews(context.packageName, R.layout.widget).apply { setImageViewBitmap(R.id.cover, cover) }) }
        }

        private suspend fun loadCover(context: Context, game: Game): Bitmap? = listOfNotNull(game.cover, game.alt).firstNotNullOfOrNull { url ->
            withTimeoutOrNull(5000) { SingletonImageLoader.get(context).execute(ImageRequest.Builder(context).data(url).size(240).allowHardware(false).build()).image?.toBitmap() }
        }?.let { withContext(Dispatchers.Default) { rounded(it) } }

        /** Cuadrada y con las esquinas redondeadas: antes de Android 12 un widget no puede recortar. */
        private fun rounded(b: Bitmap): Bitmap {
            val side = minOf(b.width, b.height)
            val out = createBitmap(side, side)
            val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { shader = BitmapShader(Bitmap.createBitmap(b, (b.width - side) / 2, (b.height - side) / 2, side, side), Shader.TileMode.CLAMP, Shader.TileMode.CLAMP) }
            Canvas(out).drawRoundRect(0f, 0f, side.toFloat(), side.toFloat(), side * 0.14f, side * 0.14f, paint)
            return out
        }

        private fun views(context: Context, hub: Hub, p: Playing?, last: Game?, cover: Bitmap?, width: Int, height: Int) = RemoteViews(context.packageName, R.layout.widget).apply {
            val open = PendingIntent.getActivity(context, 0, Intent(context, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
            setOnClickPendingIntent(R.id.widget, open)
            setInt(R.id.title, "setMaxLines", if (height < 76 || context.resources.configuration.fontScale > 1.2f) 1 else 2) // Que siempre quepa el tiempo.
            // A la altura mínima, la letra ampliada del sistema no cabría en dos líneas.
            val unit = if (height < 60) TypedValue.COMPLEX_UNIT_DIP else TypedValue.COMPLEX_UNIT_SP
            for ((view, size) in listOf(R.id.title to 14f, R.id.time to 16f, R.id.paused to 13f, R.id.idle to 13f)) setTextViewTextSize(view, unit, size)
            // Primero caben los botones y un nombre legible; la portada ocupa lo que sobre.
            val density = context.resources.displayMetrics.density
            val two = p != null && width - 76 - 52 >= 80
            val art = minOf(110, width - 76 - (if (two) 52 else 0) - 80)
            setViewVisibility(R.id.cover, if (art < 36) View.GONE else View.VISIBLE)
            if (art >= 36) setInt(R.id.cover, "setMaxWidth", (art * density).toInt())
            // El icono se pone siempre primero: cambiar el máximo no vuelve a medir la portada, y cambiar de imagen sí.
            setImageViewResource(R.id.cover, R.mipmap.ic_launcher)
            if (cover != null) setImageViewBitmap(R.id.cover, cover)
            val edge = (if (height < 60) 3 else 8) * density
            setViewPadding(R.id.widget, (8 * density).toInt(), edge.toInt(), (8 * density).toInt(), edge.toInt())
            setTextViewText(R.id.title, p?.game?.title ?: last?.title ?: tr("Elige un juego"))
            // Cada estado es una hoja del ViewFlipper: al cambiar, una se desvanece y entra la otra.
            setDisplayedChild(R.id.state, when (p?.status) { Status.PLAYING -> 0; Status.PAUSED -> 1; else -> 2 })
            setChronometer(R.id.time, SystemClock.elapsedRealtime() - (p?.elapsedNow() ?: 0), null, p?.status == Status.PLAYING)
            setTextViewText(R.id.paused, if (width < 300) tr("En pausa") else tr("En pausa, {0}", clock(p?.elapsed ?: 0)))
            setTextViewText(R.id.idle, if (last == null) tr("Toca para empezar") else tr("Sin partida"))
            val playing = p?.status == Status.PLAYING
            // Si quien publica es el PC, empezar una partida necesita la app abierta.
            val again = p == null && last != null && DiscordDirect.included && hub.target.value != Target.PC
            setViewVisibility(R.id.main, if (p != null || again) View.VISIBLE else View.GONE)
            setImageViewResource(R.id.main, if (playing) R.drawable.ic_pause else R.drawable.ic_play)
            setContentDescription(R.id.main, if (playing) tr("Pausar") else if (p != null) tr("Reanudar") else tr("Volver a jugar"))
            setOnClickPendingIntent(R.id.main, PresenceService.action(context, if (playing) PresenceService.PAUSE else if (p != null) PresenceService.RESUME else PresenceService.AGAIN))
            setViewVisibility(R.id.stop, if (two) View.VISIBLE else View.GONE)
            setContentDescription(R.id.stop, tr("Detener"))
            setOnClickPendingIntent(R.id.stop, PresenceService.action(context, PresenceService.STOP))
        }

        fun canOffer(context: Context) = AppWidgetManager.getInstance(context)?.isRequestPinAppWidgetSupported == true
        /** Android pregunta antes de ponerlo. */
        fun offer(context: Context) { AppWidgetManager.getInstance(context).requestPinAppWidget(ComponentName(context, PlayWidget::class.java), null, null) }
    }
}
