package com.switch2presence.mobile

import android.app.Activity
import android.content.Context
import android.os.SystemClock
import android.util.Log
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch

/** Publica desde el propio móvil con el SDK oficial de Discord. Todo se llama desde el hilo principal. */
object DiscordDirect {
    enum class State { NO_SDK, NO_DISCORD, IDLE, SENDING, PUBLISHED, FAILED }

    val included = BuildConfig.DISCORD_SDK
    val state = MutableStateFlow(State.IDLE)
    private var pump: Job? = null
    private var loaded = false
    private var waiting = false
    private var send: (() -> Unit)? = null
    private const val RESEND = 30_000L

    fun refresh(context: Context) {
        state.value = when {
            !included -> State.NO_SDK
            !installed(context) -> State.NO_DISCORD
            state.value == State.NO_SDK || state.value == State.NO_DISCORD -> State.IDLE
            else -> state.value
        }
    }

    fun installed(context: Context) = runCatching { context.packageManager.getPackageInfo("com.discord", 0) }.isSuccess

    /**
     * El SDK se conecta a Discord a través de la Activity que recibe. Con la pantalla real, Android cortaría la conexión al cerrarla
     * y no habría ninguna cuando el servicio se reinicia solo. Esta no se muestra nunca: únicamente presta el contexto de la aplicación.
     */
    private class Host(app: Context) : Activity() { init { attachBaseContext(app) }; override fun getApplicationContext(): Context = baseContext }

    /** Por reflexión, porque el SDK puede no estar incluido al compilar. */
    private fun load(context: Context) {
        if (loaded) return
        Class.forName("com.discord.socialsdk.DiscordSocialSdkInit").getMethod("setEngineActivity", Activity::class.java).invoke(null, Host(context.applicationContext))
        System.loadLibrary("s2presence")
        nativeInit(BuildConfig.DISCORD_APP_ID)
        loaded = true
    }

    fun publish(context: Context, scope: CoroutineScope, game: Game, text: String, since: Long) {
        refresh(context)
        if (state.value == State.NO_SDK || state.value == State.NO_DISCORD) return
        runCatching {
            load(context)
            val cover = (game.cover ?: game.alt)?.takeIf { coverProblem(it) == null }?.toByteArray()
            val title = fit(game.title).toByteArray()
            val line = fit(text).toByteArray()
            send = { nativeUpdate(title, line, cover, since); waiting = true }
            state.value = State.SENDING
            send?.invoke()
            pump?.cancel()
            pump = scope.launch { keepAlive() }
        }.onFailure { state.value = State.FAILED; Log.e("S2DP", "Discord", it) }
    }

    /**
     * Atiende las respuestas del SDK y reenvía la partida cada cierto tiempo: si Android reinicia Discord, el SDK vuelve a conectarse
     * pero no la envía de nuevo. También sirve para reintentar y para no decir «Visible» cuando Discord ha dejado de contestar.
     */
    private suspend fun keepAlive() {
        var sent = SystemClock.elapsedRealtime()
        while (send != null) {
            nativePump()
            if (SystemClock.elapsedRealtime() - sent >= RESEND) {
                if (waiting) state.value = State.FAILED
                send?.invoke()
                sent = SystemClock.elapsedRealtime()
            }
            // Discord contesta en menos de un segundo. Si no lo hace, o no hay nada pendiente, no hay prisa: menos batería.
            delay(if (!waiting) 5000 else if (SystemClock.elapsedRealtime() - sent < 6000) 200 else 2000)
        }
    }

    fun clear() {
        send = null
        waiting = false
        if (loaded) { nativeClear(); nativePump() }
        if (included && state.value != State.NO_DISCORD) state.value = State.IDLE
    }

    fun stopPump() { pump?.cancel(); pump = null }

    @Suppress("unused") // La llama el código nativo.
    private fun onNativeResult(ok: Boolean) {
        waiting = false
        if (send != null) state.value = if (ok) State.PUBLISHED else State.FAILED
    }

    private external fun nativeInit(appId: Long)
    private external fun nativeUpdate(game: ByteArray, platform: ByteArray, cover: ByteArray?, startMillis: Long)
    private external fun nativeClear()
    private external fun nativePump()
}
