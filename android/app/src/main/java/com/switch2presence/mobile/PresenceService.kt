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
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel(CHANNEL, tr("Partida en curso"), NotificationManager.IMPORTANCE_LOW))
        when (intent?.action) {
            // Desde el widget la app puede no estar en memoria: primero se recupera la partida.
            PAUSE -> { hub.restore(show = false); hub.pauseLocal() }
            RESUME -> { hub.restore(); hub.resumeLocal(); hub.releasePc() }
            STOP -> { hub.restore(show = false); hub.stopLocal() }
            SAVE -> { hub.restore(); minute() }
            AGAIN -> hub.again()
            else -> hub.restore()
        }
        val playing = hub.local.value
        // Android exige mostrar la notificación siempre que se inicia el servicio, aunque se cierre enseguida.
        try { ServiceCompat.startForeground(this, 1, notification(playing), if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0) }
        // Android 12 o posterior puede negarlo si nos despertó la alarma. La partida ya está guardada; seguirá al abrir la app.
        catch (e: IllegalStateException) { android.util.Log.w("S2DP", "Servicio no permitido: ${e.message}"); stopSelf(); return START_NOT_STICKY }
        if (playing == null) { end(); return START_NOT_STICKY }
        scheduleSave()
        if (!watching) {
            watching = true
            scope.launch {
                combine(hub.local, DiscordDirect.state) { p, _ -> p }.collect { p ->
                    if (p == null) end() else getSystemService(NotificationManager::class.java).notify(1, notification(p))
                }
            }
            scope.launch { while (isActive) { delay(60_000); minute() } }
        }
        return START_STICKY
    }

    /** Con la pantalla apagada el procesador duerme y el guardado de cada minuto se detiene: esta alarma, poco frecuente, lo despierta un instante. */
    private fun scheduleSave() = getSystemService(AlarmManager::class.java).setAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, SystemClock.elapsedRealtime() + 15 * 60_000, action(SAVE))

    /** Una partida olvidada se detiene sola; el aviso se queda hasta que lo leas. */
    private fun minute() {
        val p = hub.minute() ?: return
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(NOTICES, tr("Avisos"), NotificationManager.IMPORTANCE_DEFAULT))
        val text = tr("{0} llevaba {1}. Si sigues jugando, ábrelo otra vez. Puedes cambiar el límite en Ajustes.", p.game.title, duration(p.elapsed / 1000))
        manager.notify(2, NotificationCompat.Builder(this, NOTICES).setSmallIcon(R.drawable.ic_mark).setColor(0xFFE60012.toInt()).setAutoCancel(true).setContentTitle(tr("Partida detenida")).setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text)).setContentIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)).build())
    }

    private fun end() { getSystemService(AlarmManager::class.java).cancel(action(SAVE)); stopForeground(STOP_FOREGROUND_REMOVE); stopSelf() }

    override fun onDestroy() {
        scope.cancel()
        // Si ya hay otra partida, este cierre es el de la anterior: no debe cortar su conexión.
        if (hub.local.value?.status != Status.PLAYING) DiscordDirect.stopPump()
        super.onDestroy()
    }

    private fun notification(p: Playing?): Notification {
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val b = NotificationCompat.Builder(this, CHANNEL).setSmallIcon(R.drawable.ic_mark).setContentIntent(open).setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
            .setColor(0xFFE60012.toInt()).setCategory(NotificationCompat.CATEGORY_STATUS).setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
        if (p == null) return b.setContentTitle(tr("Partida detenida")).build()
        val playing = p.status == Status.PLAYING
        return b.setContentTitle(p.game.title).setContentText(if (playing) phoneStatus(DiscordDirect.state.value) else tr("En pausa, {0}", clock(p.elapsed)))
            .setWhen(p.since).setShowWhen(playing).setUsesChronometer(playing)
            .addAction(0, if (playing) tr("Pausar") else tr("Reanudar"), action(if (playing) PAUSE else RESUME))
            .addAction(0, tr("Detener"), action(STOP)).build()
    }

    private fun action(name: String) = PendingIntent.getService(this, 0, Intent(this, PresenceService::class.java).setAction(name), PendingIntent.FLAG_IMMUTABLE)

    companion object {
        /** Para el widget: el servicio puede no estar en marcha. */
        fun action(context: Context, name: String): PendingIntent = PendingIntent.getForegroundService(context, 1, Intent(context, PresenceService::class.java).setAction(name), PendingIntent.FLAG_IMMUTABLE)
        private const val CHANNEL = "partida"
        private const val NOTICES = "avisos"
        const val AGAIN = "otra"
        const val PAUSE = "pausar"
        const val RESUME = "reanudar"
        const val STOP = "detener"
        private const val SAVE = "guardar"
    }
}

fun phoneStatus(s: DiscordDirect.State) = when (s) {
    DiscordDirect.State.NO_SDK -> tr("Solo se cuenta el tiempo: falta el componente de Discord")
    DiscordDirect.State.NO_DISCORD -> tr("Conecta tu cuenta de Discord para mostrarlo")
    DiscordDirect.State.IDLE -> tr("Sin publicar")
    DiscordDirect.State.SENDING -> tr("Enviando a Discord…")
    DiscordDirect.State.PUBLISHED -> if (DiscordDirect.usesAccount) tr("Enviado a Discord con tu cuenta") else tr("Enviado a Discord")
    DiscordDirect.State.FAILED -> if (DiscordDirect.usesAccount) tr("Sin conexión con Discord; se reintenta solo") else tr("Discord no responde. Conecta tu cuenta en Ajustes o abre Discord")
}
