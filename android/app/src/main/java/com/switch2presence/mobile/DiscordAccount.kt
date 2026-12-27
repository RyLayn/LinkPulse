package com.switch2presence.mobile

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.util.Log
import androidx.browser.customtabs.CustomTabsClient
import androidx.browser.customtabs.CustomTabsIntent
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLDecoder
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

/** Un inicio de sesión en curso. El verificador (PKCE) no sale del móvil hasta canjear el código. */
data class LoginAttempt(val app: String, val state: String, val verifier: String) {
    /** Dirección que Discord documenta para aplicaciones móviles. */
    val redirect get() = "discord-$app:/authorize/callback"
    val url get() = "https://discord.com/oauth2/authorize?" + form("response_type" to "code", "client_id" to app, "redirect_uri" to redirect, "scope" to SCOPES, "state" to state,
        "code_challenge" to encode(MessageDigest.getInstance("SHA-256").digest(verifier.toByteArray())), "code_challenge_method" to "S256")

    /** El código, o null si el usuario canceló. */
    fun readCode(answer: String): String? {
        val values = answer.substringAfter('?', "").substringBefore('#').split('&').filter { '=' in it }.associate { it.substringBefore('=') to URLDecoder.decode(it.substringAfter('='), "UTF-8") }
        if (!answer.startsWith(redirect) || values["state"] != state) throw IOException(tr("La respuesta no corresponde a este inicio de sesión."))
        values["error"]?.let { if (it == "access_denied") return null else throw IOException(values["error_description"] ?: it) }
        return values["code"]?.ifEmpty { null } ?: throw IOException(tr("Discord no devolvió el permiso."))
    }

    companion object {
        /** Lo mínimo para publicar presencia, sin mensajes, voz ni servidores. */
        const val SCOPES = "openid sdk.social_layer_presence"
        fun create(app: String) = LoginAttempt(app, random(24), random(48))
        private fun random(bytes: Int) = encode(ByteArray(bytes).also(SecureRandom()::nextBytes))
        private fun encode(b: ByteArray): String = Base64.getUrlEncoder().withoutPadding().encodeToString(b)
    }
}

private fun form(vararg p: Pair<String, String>) = p.joinToString("&") { (k, v) -> k + "=" + URLEncoder.encode(v, "UTF-8") }

data class SavedAccount(val app: String, val access: String, val refresh: String, val expires: Long, val name: String?, val avatar: String?)

/** Cuenta conectada por OAuth oficial. Guarda el permiso cifrado en el móvil; nunca ve la contraseña. */
class DiscordAccount(private val store: Store, private val scope: CoroutineScope) {
    enum class State { OUT, WORKING, IN, EXPIRED }
    data class View(val state: State, val name: String? = null, val avatar: String? = null, val error: String? = null)

    private val app = BuildConfig.DISCORD_APP_ID.toString()
    private val busy = Mutex()
    private var saved = store.account?.takeIf { it.app == app }
    val view = MutableStateFlow(show())
    val connected get() = saved?.refresh?.isNotEmpty() == true

    private fun show(error: String? = null) = saved.let { s -> View(if (s == null) State.OUT else if (s.refresh.isEmpty()) State.EXPIRED else State.IN, s?.name, s?.avatar, error) }
    private fun keep(s: SavedAccount?) { store.account = s; saved = s; view.value = show() }

    /** Abre la página de Discord en una pestaña dentro de la app. Se indica el navegador para que no se abra la app de Discord. */
    fun open(context: Context) {
        val attempt = LoginAttempt.create(app)
        store.login = attempt
        view.value = show()
        val browser = CustomTabsClient.getPackageName(context, null)
        runCatching {
            CustomTabsIntent.Builder().setShowTitle(true).setShareState(CustomTabsIntent.SHARE_STATE_OFF).setUrlBarHidingEnabled(false).build().run { intent.setPackage(browser); launchUrl(context, Uri.parse(attempt.url)) }
        }.onFailure { view.value = show(tr("No hay ningún navegador en este móvil para abrir la página de Discord.")) }
    }

    fun finish(answer: String) {
        val attempt = store.login ?: return
        store.login = null // Cada inicio sirve una sola vez.
        view.value = view.value.copy(state = State.WORKING, error = null)
        scope.launch {
            try {
                val code = attempt.readCode(answer) ?: run { view.value = show(tr("No diste el permiso, así que no se ha guardado nada.")); return@launch }
                val account = withContext(Dispatchers.IO) {
                    val token = post("token", "grant_type" to "authorization_code", "client_id" to attempt.app, "code" to code, "redirect_uri" to attempt.redirect, "code_verifier" to attempt.verifier)
                    if ("sdk.social_layer_presence" !in token.optString("scope").split(' ')) throw IOException(tr("Discord no concedió el permiso para mostrar la actividad."))
                    val me = runCatching { call("userinfo", null, token.getString("access_token")) }.getOrNull()
                    read(token, me?.text("nickname") ?: me?.text("preferred_username"), me?.text("picture"))
                }
                keep(account)
            } catch (e: IOException) { Log.w("S2DP", "Inicio de sesión: ${e.message}"); view.value = show(e.message ?: tr("No se pudo completar.")) }
            catch (e: IllegalArgumentException) { view.value = show(tr("Respuesta de Discord ilegible.")) }
            catch (e: org.json.JSONException) { view.value = show(tr("Respuesta de Discord ilegible.")) }
        }
    }

    /** Permiso vigente; lo renueva si le queda menos de un día. Null si hay que volver a iniciar sesión. */
    suspend fun token(force: Boolean): String? = busy.withLock {
        val s = saved?.takeIf { it.refresh.isNotEmpty() } ?: return null
        val left = s.expires - System.currentTimeMillis()
        if (!force && left > 86_400_000) return s.access
        try {
            // Cambiar de juego cancela esta tarea. Discord ya habría gastado el permiso anterior, así que el nuevo se guarda pase lo que pase.
            withContext(NonCancellable) {
              val fresh = withContext(Dispatchers.IO) {
                try { read(post("token", "grant_type" to "refresh_token", "client_id" to s.app, "refresh_token" to s.refresh), s.name, s.avatar) } catch (_: org.json.JSONException) { throw IOException(tr("Respuesta de Discord ilegible.")) }
              }
              if (saved != s) null /* Se desconectó mientras tanto. */ else { keep(fresh); fresh.access }
            }
        } catch (e: OAuthException) {
            if (e.code == "invalid_grant") { if (saved == s) keep(s.copy(access = "", refresh = "")); null } else if (!force && left > 0) s.access else throw e
        } catch (e: IOException) { if (!force && left > 0) s.access else throw e }
    }

    /** Borra el permiso del móvil y pide a Discord que lo anule. */
    fun signOut(done: (Boolean) -> Unit) {
        val old = saved ?: return
        keep(null)
        scope.launch { done(old.refresh.isEmpty() || withContext(Dispatchers.IO) { runCatching { post("token/revoke", "client_id" to old.app, "token" to old.refresh, "token_type_hint" to "refresh_token") }.isSuccess }) }
    }

    class OAuthException(val code: String) : IOException(when (code) {
        "invalid_client" -> tr("Discord no acepta el inicio de sesión de LinkPulse. Falta activar «Cliente público» (Public Client) en su portal.")
        "invalid_grant" -> tr("El permiso caducó. Vuelve a intentarlo.")
        else -> tr("Discord respondió: {0}.", code)
    })

    private fun read(t: JSONObject, name: String?, avatar: String?) = SavedAccount(app, t.getString("access_token"), t.getString("refresh_token"), System.currentTimeMillis() + t.getLong("expires_in") * 1000, name, avatar)
    private fun JSONObject.text(key: String) = if (isNull(key)) null else optString(key).ifBlank { null }
    private fun post(path: String, vararg p: Pair<String, String>) = call(path, form(*p), null)

    /** Los errores solo llevan el código de Discord: nada de lo enviado o recibido llega al registro. */
    private fun call(path: String, body: String?, bearer: String?): JSONObject {
        val c = URL("https://discord.com/api/v10/oauth2/$path").openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 15_000; c.readTimeout = 20_000
            c.setRequestProperty("User-Agent", "LinkPulse/1.0")
            bearer?.let { c.setRequestProperty("Authorization", "Bearer $it") }
            if (body != null) { c.doOutput = true; c.setRequestProperty("Content-Type", "application/x-www-form-urlencoded"); c.outputStream.use { it.write(body.toByteArray()) } }
            val code = c.responseCode
            val text = (if (code < 400) c.inputStream else c.errorStream)?.use { String(it.readBytes()) }.orEmpty()
            val json = runCatching { JSONObject(text.ifBlank { "{}" }) }.getOrNull()
            if (code in 200..299) return json ?: throw IOException(tr("Respuesta de Discord ilegible."))
            val error = json?.opt("error") as? String
            throw if (error != null && code in 400..401) OAuthException(error) else IOException(tr("Discord respondió con el código {0}.", code))
        } catch (e: java.net.UnknownHostException) { throw IOException(tr("No hay conexión con Discord. Comprueba Internet.")) }
        catch (e: java.net.SocketTimeoutException) { throw IOException(tr("Discord no responde. Comprueba tu conexión.")) }
        finally { c.disconnect() }
    }
}
