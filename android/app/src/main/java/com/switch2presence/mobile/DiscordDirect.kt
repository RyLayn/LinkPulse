package com.switch2presence.mobile

import android.app.Activity
import android.content.Context
import android.os.PowerManager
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
    lateinit var account: DiscordAccount
    /** Con la cuenta conectada no hace falta la app de Discord. */
    val usesAccount get() = included && account.connected
    // Estados del SDK: 0 desconectado, 3 listo; los demás son intermedios.
    private var link = 0
    private var rejected = false
    /** Se pidió cerrar y Discord aún no lo confirma: ese aviso no es de la conexión siguiente. */
    private var closing = false
    private var farewell: Job? = null
    private var work: CoroutineScope? = null

    fun refresh(context: Context) {
        state.value = when {
            !included -> State.NO_SDK
            !usesAccount && !installed(context) -> State.NO_DISCORD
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

    /** [since] = 0 no muestra el tiempo. */
    fun publish(context: Context, scope: CoroutineScope, game: Game, first: String, second: String, since: Long, link: Boolean) {
        refresh(context)
        if (state.value == State.NO_SDK || state.value == State.NO_DISCORD) return
        runCatching {
            load(context)
            val cover = (game.cover ?: game.alt)?.takeIf { coverProblem(it) == null }?.toByteArray()
            val title = fit(game.title).toByteArray()
            val line = first.ifEmpty { null }?.let { fit(it).toByteArray() }
            val more = second.ifEmpty { null }?.let { fit(it).toByteArray() }
            val page = if (link) RELEASES.toByteArray() else null
            send = { nativeUpdate(title, line, more, cover, page, tr("Conseguir LinkPulse").toByteArray(), since); waiting = true }
            state.value = State.SENDING
            work = scope
            pump?.cancel()
            farewell?.cancel() // Si aún no se había cerrado, se aprovecha la conexión.
            if (usesAccount) { waiting = false; pump = scope.launch { keepAccount(context.applicationContext) } }
            // Sin cuenta, Discord solo recibe la partida por su app cuando la conexión de la cuenta ya está cerrada.
            else { if (this.link != 0) disconnect(); pump = scope.launch { settle(); send?.invoke(); keepAlive() } }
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

    /**
     * Publica con la cuenta, sin la app de Discord. Solo se conecta mientras hay partida. Con la pantalla apagada Android dormiría el
     * procesador y Discord daría la conexión por perdida: por eso se mantiene despierto hasta pausar o detener.
     */
    private suspend fun keepAccount(context: Context) {
        val awake = context.getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "LinkPulse:partida").apply { setReferenceCounted(false) }
        var failures = 0
        var renew = false
        try {
            awake.acquire()
            while (send != null) {
                if (link != 3) {
                    settle()
                    val token = try { account.token(renew) ?: return } catch (e: java.io.IOException) { Log.w("S2DP", "Permiso: ${e.message}"); state.value = State.FAILED; delay(pause(++failures)); continue }
                    renew = false; rejected = false; link = 1
                    nativeConnect(token)
                    val end = SystemClock.elapsedRealtime() + 45_000
                    while (link != 0 && link != 3 && SystemClock.elapsedRealtime() < end) { delay(100); nativePump() }
                    if (link != 3) {
                        renew = rejected
                        disconnect()
                        state.value = State.FAILED
                        // El primer reintento es inmediato: suele ser un permiso por renovar.
                        if (failures++ > 0) delay(pause(failures))
                        continue
                    }
                }
                failures = 0
                send?.invoke()
                var asked = SystemClock.elapsedRealtime()
                val since = asked
                while (send != null && link == 3) {
                    nativePump()
                    val now = SystemClock.elapsedRealtime()
                    // Sin respuesta, o si Discord la rechazó un momento, se vuelve a enviar.
                    if (now - asked > if (waiting) 15_000 else if (state.value == State.FAILED) RESEND else Long.MAX_VALUE) { state.value = State.FAILED; send?.invoke(); asked = now }
                    if (now - since > 6 * 3_600_000L) { runCatching { account.token(false) }.getOrNull()?.let(::nativeRenew); break }
                    delay(if (waiting) 200 else 2000)
                }
                if (send == null) return
                if (link != 3) {
                    // Corte de red: el SDK se reconecta solo; se le da un margen antes de empezar de cero.
                    state.value = State.SENDING
                    val end = SystemClock.elapsedRealtime() + 45_000
                    while (link != 0 && link != 3 && SystemClock.elapsedRealtime() < end) { delay(500); nativePump() }
                }
            }
        } finally { runCatching { awake.release() } }
    }

    private fun pause(failures: Int) = minOf(60_000L, 2_000L shl minOf(failures, 5))

    private fun disconnect() { closing = link != 0; link = 0; nativeDisconnect(); nativePump() }

    /** Atiende al SDK hasta que confirma el cierre, tres segundos como mucho. */
    private suspend fun settle() {
        val end = SystemClock.elapsedRealtime() + 3_000
        while (closing && SystemClock.elapsedRealtime() < end) { nativePump(); delay(50) }
        closing = false
    }

    fun clear() {
        send = null
        waiting = false
        pump?.cancel()
        if (loaded) {
            nativeClear(); nativePump()
            // La despedida necesita un instante para que la partida desaparezca del perfil al momento.
            if (link != 0) farewell = work?.launch { repeat(6) { delay(50); nativePump() }; disconnect(); settle() }
        }
        if (included && state.value != State.NO_DISCORD) state.value = State.IDLE
    }

    fun stopPump() { pump?.cancel(); pump = null }

    @Suppress("unused") // La llama el código nativo.
    private fun onNativeResult(ok: Boolean) {
        waiting = false
        if (send != null) state.value = if (ok) State.PUBLISHED else State.FAILED
    }

    @Suppress("unused") // La llama el código nativo.
    private fun onNativeStatus(status: Int, code: Int) {
        if (closing) { if (status == 0) closing = false; return }
        if (status == 0) { rejected = code == 401 || code == 4004; if (link != 0) Log.w("S2DP", "Discord cerró la conexión ($code)") }
        link = status
    }

    private external fun nativeConnect(token: String)
    private external fun nativeRenew(token: String)
    private external fun nativeDisconnect()
    private external fun nativeInit(appId: Long)
    private external fun nativeUpdate(game: ByteArray, platform: ByteArray?, detail: ByteArray?, cover: ByteArray?, page: ByteArray?, label: ByteArray, startMillis: Long)
    private external fun nativeClear()
    private external fun nativePump()
}
