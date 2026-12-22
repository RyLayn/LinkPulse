package com.switch2presence.mobile

import android.app.AlarmManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

/** Mantiene viva la partida con la pantalla apagada y ofrece Pausar y Detener en la notificación. */
class PresenceService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var watching = false

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel(CHANNEL, "Partida en curso", NotificationManager.IMPORTANCE_LOW))
        when (intent?.action) {
            PAUSE -> hub.pauseLocal()
            RESUME -> hub.resumeLocal()
            STOP -> hub.stopLocal()
            SAVE -> { hub.restore(); hub.save() }
            else -> hub.restore()
        }
        val playing = hub.local.value
        // Android exige mostrar la notificación siempre que se inicia el servicio, aunque se cierre enseguida.
        ServiceCompat.startForeground(this, 1, notification(playing), if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0)
        if (playing == null) { end(); return START_NOT_STICKY }
        scheduleSave()
        if (!watching) {
            watching = true
            scope.launch {
                combine(hub.local, DiscordDirect.state) { p, _ -> p }.collect { p ->
                    if (p == null) end() else getSystemService(NotificationManager::class.java).notify(1, notification(p))
                }
            }
            scope.launch { while (isActive) { delay(60_000); hub.save() } }
        }
        return START_STICKY
    }

    /** Con la pantalla apagada el procesador duerme y el guardado de cada minuto se detiene: esta alarma, poco frecuente, lo despierta un instante. */
    private fun scheduleSave() = getSystemService(AlarmManager::class.java).setAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, SystemClock.elapsedRealtime() + 15 * 60_000, action(SAVE))

    private fun end() { getSystemService(AlarmManager::class.java).cancel(action(SAVE)); stopForeground(STOP_FOREGROUND_REMOVE); stopSelf() }

    override fun onDestroy() { scope.cancel(); DiscordDirect.stopPump(); super.onDestroy() }

    private fun notification(p: Playing?): Notification {
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val b = NotificationCompat.Builder(this, CHANNEL).setSmallIcon(R.drawable.ic_mark).setContentIntent(open).setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
            .setColor(0xFFE60012.toInt()).setCategory(NotificationCompat.CATEGORY_STATUS).setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
        if (p == null) return b.setContentTitle("Partida detenida").build()
        val playing = p.status == Status.PLAYING
        return b.setContentTitle(p.game.title).setContentText(if (playing) phoneStatus(DiscordDirect.state.value) else "En pausa, ${clock(p.elapsed)}")
            .setWhen(p.since).setShowWhen(playing).setUsesChronometer(playing)
            .addAction(0, if (playing) "Pausar" else "Reanudar", action(if (playing) PAUSE else RESUME))
            .addAction(0, "Detener", action(STOP)).build()
    }

    private fun action(name: String) = PendingIntent.getService(this, 0, Intent(this, PresenceService::class.java).setAction(name), PendingIntent.FLAG_IMMUTABLE)

    companion object {
        private const val CHANNEL = "partida"
        private const val PAUSE = "pausar"
        private const val RESUME = "reanudar"
        private const val STOP = "detener"
        private const val SAVE = "guardar"
    }
}

fun phoneStatus(s: DiscordDirect.State) = when (s) {
    DiscordDirect.State.NO_SDK -> "Solo se cuenta el tiempo: falta el componente de Discord"
    DiscordDirect.State.NO_DISCORD -> "Instala Discord en este móvil para mostrarlo"
    DiscordDirect.State.IDLE -> "Sin publicar"
    DiscordDirect.State.SENDING -> "Enviando a Discord…"
    DiscordDirect.State.PUBLISHED -> "Enviado a Discord"
    DiscordDirect.State.FAILED -> "Discord no responde. Abre Discord e inicia sesión; se reintenta solo"
}
