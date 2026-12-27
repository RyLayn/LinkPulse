package com.switch2presence.mobile

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.core.content.edit
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.security.KeyStore
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Datos guardados en el móvil: historial, juegos propios, favoritos, ajustes y vinculación. */
class Store(private val context: Context) : SQLiteOpenHelper(context, "datos.db", null, 1) {
    private val prefs = context.getSharedPreferences("ajustes", Context.MODE_PRIVATE)

    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("CREATE TABLE sessions(uid TEXT PRIMARY KEY, game TEXT NOT NULL, game_id TEXT NOT NULL, start INTEGER NOT NULL, ending INTEGER NOT NULL, seconds INTEGER NOT NULL, closed INTEGER NOT NULL DEFAULT 0, sent INTEGER NOT NULL DEFAULT 0)")
        db.execSQL("CREATE INDEX ix_start ON sessions(start DESC)")
        db.execSQL("CREATE TABLE custom(id TEXT PRIMARY KEY, game TEXT NOT NULL)")
    }

    override fun onUpgrade(db: SQLiteDatabase, old: Int, new: Int) = Unit

    /** Catálogo incluido (el mismo del PC, ya ordenado) más los juegos propios. */
    fun loadGames(): List<Game> {
        val list = ArrayList<Game>(21000)
        val shared = HashMap<String, String>(8000)
        context.assets.open("catalogo.txt").let { BufferedReader(InputStreamReader(it, Charsets.UTF_8), 65536) }.use { r -> while (true) list += parseEntry(r.readLine() ?: break, shared) }
        // Una versión nueva de la app trae un catálogo más reciente que las novedades descargadas antes.
        if (prefs.getString("catalogo_base", null) != BuildConfig.CATALOG_DATE) {
            updates.clear()
            prefs.edit { putString("catalogo_base", BuildConfig.CATALOG_DATE); remove("catalogo_visto") }
        }
        return merge(list, updates.games() + customGames())
    }

    private fun customGames(): List<Game> = readableDatabase.rawQuery("SELECT game FROM custom", null).use { c -> buildList { while (c.moveToNext()) add(Game.fromJson(JSONObject(c.getString(0)))) } }

    fun addCustom(title: String, platform: Int, cover: String?): Game {
        val game = Game("c:" + UUID.randomUUID().toString().replace("-", ""), title.trim(), platform, cover?.trim()?.ifEmpty { null })
        writableDatabase.insertOrThrow("custom", null, ContentValues().apply { put("id", game.id); put("game", game.toJson().toString()) })
        return game
    }

    fun deleteCustom(game: Game) { writableDatabase.delete("custom", "id=?", arrayOf(game.id)) }

    val updates = CatalogUpdates(File(context.filesDir, "novedades.txt"))
    /** Última vez que se preguntó a Nintendo por juegos nuevos (ms), o 0. */
    var catalogChecked: Long
        get() = prefs.getLong("catalogo_visto", 0)
        set(v) = prefs.edit { putLong("catalogo_visto", v) }

    /** Una línea por juego: identificador, 1 o 0 y momento del cambio. Hasta la 1.4 era solo el conjunto de identificadores. */
    var marks: Map<String, Mark>
        get() = prefs.getString("favoritos2", null)?.let { t -> t.lines().filter { it.isNotEmpty() }.associate { l -> l.split('\t').let { it[0] to Mark(it[1] == "1", it[2].toLong()) } } }
            ?: prefs.getStringSet("favoritos", emptySet())!!.associateWith { Mark(true, 0) }
        set(v) = prefs.edit { putString("favoritos2", v.entries.joinToString("\n") { (id, m) -> "$id\t${if (m.favorite) 1 else 0}\t${m.at}" }) }

    var look: Look
        get() = runCatching {
            val o = JSONObject(prefs.getString("aspecto", null)!!)
            Look(Tone.valueOf(o.getString("tone")), o.getString("color"), o.getInt("hue").coerceIn(0, 359), Backdrop.valueOf(o.getString("backdrop")), CoverScale.valueOf(o.getString("covers")), o.getBoolean("motion"))
        }.getOrDefault(Look())
        set(v) = prefs.edit { putString("aspecto", JSONObject().put("tone", v.tone.name).put("color", v.color).put("hue", v.hue).put("backdrop", v.backdrop.name).put("covers", v.covers.name).put("motion", v.motion).toString()) }

    fun saveSession(s: Session, closed: Boolean) {
        writableDatabase.replaceOrThrow("sessions", null, ContentValues().apply {
            put("uid", s.uid); put("game", s.game.toJson().toString()); put("game_id", s.game.id); put("start", s.start); put("ending", s.end); put("seconds", s.seconds); put("closed", if (closed) 1 else 0)
        })
    }

    /** Sesiones que quedaron a medias porque Android cerró la app: se cierran con el último progreso guardado. */
    fun closeInterrupted(except: String?) { writableDatabase.execSQL("UPDATE sessions SET closed=1 WHERE closed=0 AND uid<>?", arrayOf(except ?: "")) }

    fun sessions(where: String = "closed=1", limit: Int = 200): List<Session> =
        readableDatabase.rawQuery("SELECT uid,game,start,ending,seconds FROM sessions WHERE $where ORDER BY start DESC LIMIT $limit", null).use { c ->
            buildList { while (c.moveToNext()) add(Session(c.getString(0), Game.fromJson(JSONObject(c.getString(1))), c.getLong(2), c.getLong(3), c.getLong(4))) }
        }

    fun deleteSession(uid: String) { writableDatabase.delete("sessions", "uid=? AND closed=1", arrayOf(uid)) }

    fun markSent(list: List<Session>) = writableDatabase.run {
        beginTransaction()
        try { list.forEach { execSQL("UPDATE sessions SET sent=1 WHERE uid=?", arrayOf(it.uid)) }; setTransactionSuccessful() } finally { endTransaction() }
    }

    var target: Target
        get() = runCatching { Target.valueOf(prefs.getString("destino", null)!!) }.getOrDefault(Target.AUTO)
        set(v) = prefs.edit { putString("destino", v.name) }
    var platformText: String
        get() = prefs.getString("texto", null)?.ifBlank { null } ?: tr("Jugando en Nintendo Switch 2")
        set(v) = prefs.edit { putString("texto", v.trim()) }
    var recent: List<String>
        get() = prefs.getString("recientes", null)?.split('\n') ?: emptyList()
        set(v) = prefs.edit { putString("recientes", v.take(60).joinToString("\n")) }
    /** Último juego publicado desde este móvil, para repetirlo desde los ajustes rápidos. */
    var last: Game?
        get() = prefs.getString("ultimo", null)?.let { runCatching { Game.fromJson(JSONObject(it)) }.getOrNull() }
        set(v) = prefs.edit { putString("ultimo", v?.toJson()?.toString()) }
    /** Horas seguidas tras las que se detiene una partida olvidada; 0 = nunca. */
    var limit: Int
        get() = prefs.getInt("limite", 12)
        set(v) = prefs.edit { putInt("limite", v) }

    /** Último modo de consola elegido. */
    var consoleMode: ConsoleMode
        get() = runCatching { ConsoleMode.valueOf(prefs.getString("consola", null)!!) }.getOrDefault(ConsoleMode.Auto)
        set(v) = prefs.edit { putString("consola", v.name) }
    var showTime: Boolean
        get() = prefs.getBoolean("mostrar_tiempo", true)
        set(v) = prefs.edit { putBoolean("mostrar_tiempo", v) }
    /** Vacío = no se muestra. */
    var friendCode: String
        get() = prefs.getString("codigo_amigo", null).orEmpty()
        set(v) = prefs.edit { putString("codigo_amigo", v) }
    /** Botón del perfil que lleva a la descarga de LinkPulse. */
    var linkButton: Boolean
        get() = prefs.getBoolean("boton_enlace", false)
        set(v) = prefs.edit { putBoolean("boton_enlace", v) }

    var checkUpdates: Boolean
        get() = prefs.getBoolean("avisar_version", true)
        set(v) = prefs.edit { putBoolean("avisar_version", v) }
    var updateChecked: Long
        get() = prefs.getLong("version_vista", 0)
        set(v) = prefs.edit { putLong("version_vista", v) }
    var latest: String?
        get() = prefs.getString("version_ultima", null)
        set(v) = prefs.edit { putString("version_ultima", v) }
    var dismissed: String?
        get() = prefs.getString("version_descartada", null)
        set(v) = prefs.edit { putString("version_descartada", v) }

    /** Partida en curso, para recuperarla si Android reinicia el servicio. */
    var active: String?
        get() = prefs.getString("partida", null)
        set(v) = prefs.edit(commit = true) { putString("partida", v) }

    /** Nombre del PC sin descifrar el token: descifrar tarda y no hace falta para dibujar la pantalla. */
    val pcName: String? get() = prefs.getString("pc", null)?.let { runCatching { JSONObject(it).getString("name") }.getOrNull() }

    /** PC vinculado. El token se cifra con una clave que no puede salir del almacén seguro de Android. */
    var pc: PairedPc?
        get() = prefs.getString("pc", null)?.let { text ->
            runCatching {
                val o = JSONObject(text)
                PairedPc(o.getString("name"), o.getJSONArray("hosts").let { a -> List(a.length(), a::getString) }, o.getInt("port"), o.getString("fingerprint"), decrypt(o.getString("token")))
            }.getOrNull()
        }
        set(v) = prefs.edit {
            if (v == null) remove("pc") else putString("pc", JSONObject().put("name", v.name).put("hosts", JSONArray(v.hosts)).put("port", v.port).put("fingerprint", v.fingerprint).put("token", encrypt(v.token)).toString())
        }

    /** Cuenta de Discord. Todo cifrado, también el nombre. */
    var account: SavedAccount?
        get() = prefs.getString("cuenta", null)?.let { text ->
            runCatching { JSONObject(decrypt(text)).run { SavedAccount(getString("app"), getString("access"), getString("refresh"), getLong("expires"), optString("name").ifEmpty { null }, optString("avatar").ifEmpty { null }) } }.getOrNull()
        }
        set(v) = prefs.edit(commit = true) {
            if (v == null) remove("cuenta") else putString("cuenta", encrypt(JSONObject().put("app", v.app).put("access", v.access).put("refresh", v.refresh).put("expires", v.expires).put("name", v.name.orEmpty()).put("avatar", v.avatar.orEmpty()).toString()))
        }

    /** Inicio de sesión en curso: Android puede cerrar la app mientras se usa el navegador. */
    var login: LoginAttempt?
        get() = prefs.getString("inicio", null)?.let { t -> runCatching { decrypt(t).split('\n').let { LoginAttempt(it[0], it[1], it[2]) } }.getOrNull() }
        set(v) = prefs.edit(commit = true) { if (v == null) remove("inicio") else putString("inicio", encrypt(listOf(v.app, v.state, v.verifier).joinToString("\n"))) }

    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey("pc", null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
            init(KeyGenParameterSpec.Builder("pc", KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT).setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build())
            generateKey()
        }
    }

    private fun encrypt(text: String): String = Cipher.getInstance("AES/GCM/NoPadding").run { init(Cipher.ENCRYPT_MODE, key()); Base64.encodeToString(iv + doFinal(text.toByteArray()), Base64.NO_WRAP) }
    private fun decrypt(text: String): String {
        val b = Base64.decode(text, Base64.NO_WRAP)
        return Cipher.getInstance("AES/GCM/NoPadding").run { init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, b, 0, 12)); String(doFinal(b, 12, b.size - 12)) }
    }
}

data class PairedPc(val name: String, val hosts: List<String>, val port: Int, val fingerprint: String, val token: String)
