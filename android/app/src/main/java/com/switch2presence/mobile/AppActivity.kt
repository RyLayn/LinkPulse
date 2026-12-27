package com.switch2presence.mobile

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.res.Configuration
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat

class AppActivity : ComponentActivity() {
    private val askNotifications = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        // La partida empezó antes de responder: sin esto, su notificación no aparecería.
        if (granted && hub.local.value != null) ContextCompat.startForegroundService(this, Intent(this, PresenceService::class.java))
    }

    /** El tamaño de letra elegido se suma al del móvil y vale también para los diálogos. */
    override fun attachBaseContext(base: Context) {
        super.attachBaseContext(base)
        val system = base.resources.configuration.fontScale
        val size = base.hub.look.value.text
        if (size != TextSize.NORMAL) applyOverrideConfiguration(Configuration().apply { fontScale = (system * size.scale).coerceAtMost(maxOf(system, 2f)) })
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val bars = SystemBarStyle.dark(0)
        enableEdgeToEdge(bars, bars)
        hub.loadGames()
        hub.restore()
        if (savedInstanceState == null) read(intent)
        setContent { MainScreen(hub) { if (Build.VERSION.SDK_INT >= 33) askNotifications.launch(Manifest.permission.POST_NOTIFICATIONS) } }
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); read(intent) }

    private fun read(intent: Intent) {
        // Desde «Recientes», Android vuelve a entregar el último enlace, ya usado.
        if (intent.flags and Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY != 0) return
        val data = intent.data ?: return
        if (data.scheme?.startsWith("discord-") == true) { hub.account.finish(data.toString()); return }
        PairingLink.parse(data.toString())?.let { hub.pairing.value = Pairing(it) } ?: run { hub.message.value = tr("Ese enlace de vinculación no es válido.") }
    }

    override fun onStart() {
        super.onStart()
        // Tras cerrarse la app, Android pudo negar el servicio: sin él no hay notificación ni se guarda el tiempo cada minuto.
        if (hub.local.value != null && !PresenceService.running) ContextCompat.startForegroundService(this, Intent(this, PresenceService::class.java))
        DiscordDirect.refresh(this)
        // Discord pudo instalarse con la partida ya empezada.
        if (DiscordDirect.state.value == DiscordDirect.State.IDLE) hub.publish()
        hub.pc.show()
        hub.refreshDay()
        hub.checkCatalog()
        hub.resumeCovers()
        hub.checkUpdate()
    }
    override fun onStop() { super.onStop(); if (!isChangingConfigurations) { hub.pc.hide(); runCatching { AppIcon.apply(this, hub.store.icon) } } }
}
