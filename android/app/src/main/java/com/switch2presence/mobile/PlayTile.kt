package com.switch2presence.mobile

import android.app.PendingIntent
import android.content.ComponentName
import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/** Botón de los ajustes rápidos: detiene la partida de este móvil o vuelve al último juego, sin abrir la app. */
class PlayTile : TileService() {
    private var job: Job? = null

    override fun onStartListening() {
        job?.cancel()
        job = CoroutineScope(Dispatchers.Main.immediate).launch { hub.local.collect(::show) }
    }

    override fun onStopListening() { job?.cancel(); job = null }
    override fun onDestroy() { job?.cancel(); super.onDestroy() }

    private fun show(p: Playing?) {
        val tile = qsTile ?: return
        val playing = p?.status == Status.PLAYING
        tile.state = if (playing) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        val text = when { playing -> p!!.game.title; p != null -> tr("En pausa"); else -> hub.store.last?.title ?: tr("Elegir juego") }
        if (Build.VERSION.SDK_INT >= 29) { tile.label = getString(R.string.app_name); tile.subtitle = text } else tile.label = text
        tile.updateTile()
    }

    override fun onClick() {
        if (hub.local.value?.status == Status.PLAYING) { hub.stopLocal(); return }
        // Si quien publica es el PC, o no hay nada que repetir, hace falta la app.
        if (hub.target.value == Target.PC || (hub.local.value == null && hub.store.last == null)) { open(); return }
        // Android puede negar el inicio en segundo plano; entonces se abre la app.
        runCatching { ContextCompat.startForegroundService(this, Intent(this, PresenceService::class.java).setAction(PresenceService.AGAIN)) }.onFailure { open() }
    }

    @Suppress("DEPRECATION", "StartActivityAndCollapseDeprecated")
    private fun open() {
        val intent = Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (Build.VERSION.SDK_INT >= 34) startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE)) else startActivityAndCollapse(intent)
    }

    companion object {
        /** Desde Android 13 la app puede ofrecer añadir el botón; antes se añade a mano. */
        fun offer(context: android.content.Context) {
            if (Build.VERSION.SDK_INT >= 33) context.getSystemService(android.app.StatusBarManager::class.java).requestAddTileService(ComponentName(context, PlayTile::class.java), context.getString(R.string.app_name),
                android.graphics.drawable.Icon.createWithResource(context, R.drawable.ic_mark), context.mainExecutor) { }
        }
    }
}
