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
class Store(private val context: Context) : SQLiteOpenHelper(context, "datos.db", null, 3) {
    private val prefs = context.getSharedPreferences("ajustes", Context.MODE_PRIVATE)

    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("CREATE TABLE sessions(uid TEXT PRIMARY KEY, game TEXT NOT NULL, game_id TEXT NOT NULL, start INTEGER NOT NULL, ending INTEGER NOT NULL, seconds INTEGER NOT NULL, closed INTEGER NOT NULL DEFAULT 0, sent INTEGER NOT NULL DEFAULT 0)")
        db.execSQL("CREATE INDEX ix_start ON sessions(start DESC)")
        db.execSQL("CREATE TABLE custom(id TEXT PRIMARY KEY, game TEXT NOT NULL)")
        addSync(db)
        addPersonal(db)
    }

    override fun onUpgrade(db: SQLiteDatabase, old: Int, new: Int) { if (old < 2) addSync(db); if (old < 3) addPersonal(db) }

    /** Perfiles, listas, ajustes por juego, filtros y temas guardados, con lo que las versiones anteriores a la 1.14 tenían en los ajustes. Con fecha mínima: cualquier cambio posterior, aquí o en el PC, manda. */
    private fun addPersonal(db: SQLiteDatabase) {
        db.execSQL("CREATE TABLE personal(kind TEXT NOT NULL, id TEXT NOT NULL, data TEXT NOT NULL, at INTEGER NOT NULL, PRIMARY KEY(kind,id))")
        fun put(id: String, item: Pair<String, String>) = db.execSQL("INSERT INTO personal(kind,id,data,at) VALUES(?,?,?,1)", arrayOf(item.first, id, item.second))
        prefs.getString("codigo_amigo", null)?.ifEmpty { null }?.let { put(Personal.FRIEND, Personal.item(Friend(it, true))) }
        val text = prefs.getString("texto", null)?.ifBlank { null }?.takeIf { it != Profile.FIRST && it != tr(Profile.FIRST) }
        val time = prefs.getBoolean("mostrar_tiempo", true); val link = prefs.getBoolean("boton_enlace", false)
        if (text != null || !time || link) put(Profile.FULL, Personal.item(Profile.all[0].copy(first = text ?: Profile.FIRST, time = time, link = link)))
    }

    fun personal(): List<PersonalItem> = readableDatabase.rawQuery("SELECT kind,id,data,at FROM personal", null).use { c -> buildList { while (c.moveToNext()) add(PersonalItem(c.getString(0), c.getString(1), c.getString(2), c.getLong(3))) } }
    fun savePersonal(items: Collection<PersonalItem>) = together { items.forEach { execSQL("INSERT OR REPLACE INTO personal(kind,id,data,at) VALUES(?,?,?,?)", arrayOf<Any>(it.kind, it.id, it.data, it.at)) } }
    /** Segundos jugados a un juego, sin la partida en curso. */
    fun played(game: String) = android.database.DatabaseUtils.longForQuery(readableDatabase, "SELECT COALESCE(SUM(seconds),0) FROM sessions WHERE closed=1 AND game_id=?", arrayOf(game))

    /** Fichas de los juegos y partidas borradas aquí, para borrarlas también en el PC. */
    private fun addSync(db: SQLiteDatabase) {
        db.execSQL("CREATE TABLE cards(id TEXT PRIMARY KEY, game TEXT NOT NULL, state INTEGER NOT NULL, rating INTEGER NOT NULL, note TEXT NOT NULL, at INTEGER NOT NULL, sent INTEGER NOT NULL DEFAULT 0)")
        db.execSQL("CREATE TABLE gone(uid TEXT PRIMARY KEY, sent INTEGER NOT NULL DEFAULT 0)")
    }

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
            Look(Tone.valueOf(o.getString("tone")), o.getString("color"), o.getInt("hue").coerceIn(0, 359), Backdrop.valueOf(o.getString("backdrop")), CoverScale.valueOf(o.getString("covers")), o.getBoolean("motion"),
                named(o.text("corners"), Corners.SOFT), named(o.text("glass"), Glass.SOLID), named(o.text("pace"), Pace.NORMAL), named(o.text("text"), TextSize.NORMAL), named(o.text("view"), LibraryView.GRID))
        }.getOrDefault(Look())
        set(v) = prefs.edit { putString("aspecto", JSONObject().put("tone", v.tone.name).put("color", v.color).put("hue", v.hue).put("backdrop", v.backdrop.name).put("covers", v.covers.name).put("motion", v.motion)
            .put("corners", v.corners.name).put("glass", v.glass.name).put("pace", v.pace.name).put("text", v.text.name).put("view", v.view.name).toString()) }
    /** Icono elegido para la app. Se cambia al salir de ella. */
    var icon: AppIcon
        get() = named(prefs.getString("icono", null), AppIcon.CLASSIC)
        set(v) = prefs.edit { putString("icono", v.name) }
    var home: List<String>
        get() = prefs.getString("inicio_bloques", null)?.split('\n').orEmpty().filter(String::isNotEmpty)
        set(v) = prefs.edit { putString("inicio_bloques", v.joinToString("\n")) }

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

    private fun <T> together(work: SQLiteDatabase.() -> T): T = writableDatabase.run {
        beginTransaction()
        try { work().also { setTransactionSuccessful() } } finally { endTransaction() }
    }

    fun deleteSession(uid: String) = together {
        if (delete("sessions", "uid=? AND closed=1", arrayOf(uid)) > 0) execSQL("INSERT OR REPLACE INTO gone(uid,sent) VALUES(?,0)", arrayOf(uid))
    }

    /** Borra todas las partidas terminadas. La que está en marcha y las fichas se quedan. */
    fun deleteSessions() = together {
        execSQL("INSERT OR REPLACE INTO gone(uid,sent) SELECT uid,0 FROM sessions WHERE closed=1")
        execSQL("DELETE FROM sessions WHERE closed=1")
    }

    fun sessionsOf(game: String) = sessions("closed=1 AND game_id=" + android.database.DatabaseUtils.sqlEscapeString(game), Int.MAX_VALUE)

    fun markSent(list: List<Session>) = together { list.forEach { execSQL("UPDATE sessions SET sent=1 WHERE uid=?", arrayOf(it.uid)) } }

    fun cards(where: String = "state<>0 OR rating<>0 OR note<>''"): List<Card> = readableDatabase.rawQuery("SELECT game,state,rating,note,at FROM cards WHERE $where", null).use { c ->
        buildList { while (c.moveToNext()) add(Card(Game.fromJson(JSONObject(c.getString(0))), CardState.entries.getOrElse(c.getInt(1)) { CardState.NONE }, c.getInt(2), c.getString(3), c.getLong(4))) }
    }

    fun saveCard(c: Card, sent: Boolean = false) {
        // Mientras se escribía pudo llegar una más nueva del PC.
        if (!sent && cards("id=" + android.database.DatabaseUtils.sqlEscapeString(c.game.id)).any { it.at > c.at && it.at <= System.currentTimeMillis() }) return
        writableDatabase.replaceOrThrow("cards", null, ContentValues().apply { put("id", c.game.id); put("game", c.game.toJson().toString()); put("state", c.state.ordinal); put("rating", c.rating); put("note", c.note); put("at", c.at); put("sent", if (sent) 1 else 0) })
    }

    /** Lo siguiente que hay que mandar al PC, en partes que siempre admite. */
    fun outgoing() = Outgoing(
        readableDatabase.rawQuery("SELECT uid FROM gone WHERE sent=0 LIMIT 200", null).use { c -> buildList { while (c.moveToNext()) add(c.getString(0)) } },
        sessions("closed=1 AND sent=0", 100).map { it.sane() }, cards("sent=0 LIMIT 40"))

    /** Guarda lo que respondió el PC y da por enviado lo que se mandó. Devuelve si cambió algo aquí. */
    fun apply(sent: Outgoing, r: Incoming): Boolean = together {
        var changed = false
        // Otro PC, o el mismo con la base de datos nueva o restaurada: no tiene lo que se mandó antes. Al actualizar desde la 1.11 no se repite: volvería lo borrado allí.
        if (syncStore != null && (r.store != syncStore || r.revision < syncRevision)) for (t in listOf("sessions", "cards", "gone")) execSQL("UPDATE $t SET sent=0")
        sent.deleted.forEach { execSQL("UPDATE gone SET sent=1 WHERE uid=?", arrayOf(it)) }
        sent.sessions.forEach { execSQL("UPDATE sessions SET sent=1 WHERE uid=?", arrayOf(it.uid)) }
        sent.cards.forEach { execSQL("UPDATE cards SET sent=1 WHERE id=? AND at=?", arrayOf<Any>(it.game.id, it.at)) } // Si se cambió mientras tanto, se manda otra vez.
        r.deleted.forEach { uid ->
            if (delete("sessions", "uid=? AND closed=1", arrayOf(uid)) > 0) changed = true
            execSQL("INSERT OR IGNORE INTO gone(uid,sent) VALUES(?,1)", arrayOf(uid))
        }
        r.sessions.forEach { s ->
            if (android.database.DatabaseUtils.longForQuery(this, "SELECT COUNT(*) FROM gone WHERE uid=? AND sent=0", arrayOf(s.uid)) > 0) return@forEach // Borrada aquí; el PC aún no lo sabe.
            delete("gone", "uid=?", arrayOf(s.uid))
            val row = ContentValues().apply { put("uid", s.uid); put("game", s.game.toJson().toString()); put("game_id", s.game.id); put("start", s.start); put("ending", s.end); put("seconds", s.seconds); put("closed", 1); put("sent", 1) }
            if (insertWithOnConflict("sessions", null, row, SQLiteDatabase.CONFLICT_IGNORE) > 0) changed = true
        }
        r.cards.forEach { c ->
            val mine = cards("id=" + android.database.DatabaseUtils.sqlEscapeString(c.game.id)).firstOrNull()
            if (replaces(mine, c)) { saveCard(c, sent = true); changed = true }
        }
        changed
    }.also { prefs.edit(commit = true) { putString("sync_pc", r.store); putLong("sync_hasta", r.revision) } } // Después de guardar: si se corta antes, se pide otra vez.

    /** Se vincula un PC distinto: hay que mandárselo todo. */
    fun forgetSync() = prefs.edit(commit = true) { putString("sync_pc", ""); remove("sync_hasta") }
    val shared get() = !syncStore.isNullOrEmpty()

    /** Base de datos del PC con la que se sincronizó y hasta qué cambio. Null si nunca. */
    val syncStore: String? get() = prefs.getString("sync_pc", null)
    val syncRevision: Long get() = prefs.getLong("sync_hasta", 0)

    var target: Target
        get() = runCatching { Target.valueOf(prefs.getString("destino", null)!!) }.getOrDefault(Target.AUTO)
        set(v) = prefs.edit { putString("destino", v.name) }
    /** Guardar las portadas de todo el catálogo, también las de los juegos que vayan saliendo. */
    var allCovers: Boolean
        get() = prefs.getBoolean("todas_portadas", false)
        set(v) = prefs.edit { putBoolean("todas_portadas", v) }
    /** Hay alguna de ellas guardada. Se consulta con cada portada que se dibuja. */
    var anyCovers: Boolean
        get() = prefs.getBoolean("alguna_portada", false)
        set(v) = prefs.edit { putBoolean("alguna_portada", v) }
    /** El historial se abre por juegos en vez de por partidas. */
    var historyByGame: Boolean
        get() = prefs.getBoolean("historial_juegos", false)
        set(v) = prefs.edit { putBoolean("historial_juegos", v) }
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
