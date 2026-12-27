package hehs.inkcanvas.qiqi.assistant

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import org.json.JSONArray
import org.json.JSONObject
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

internal interface ProfileSecrets {
    fun seal(scope: String, key: String): String
    fun unseal(scope: String, record: String): String
}

/** The master key never leaves Android Keystore. Only the IV and authenticated ciphertext enter preferences. */
internal class AndroidProfileSecrets : ProfileSecrets {
    private fun master(create: Boolean): SecretKey {
        val keys = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val key = keys.getKey(ALIAS, null)
        if (key is SecretKey) return key
        check(create)
        val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setKeySize(256)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .build()
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
            init(spec)
            generateKey()
        }
    }

    override fun seal(scope: String, key: String): String {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, master(true))
        cipher.updateAAD(scope.toByteArray(Charsets.UTF_8))
        check(cipher.iv.size == 12)
        val clear = key.toByteArray(Charsets.UTF_8)
        return try {
            Base64.getEncoder().encodeToString(cipher.iv + cipher.doFinal(clear))
        } finally { clear.fill(0) }
    }

    override fun unseal(scope: String, record: String): String {
        val bytes = Base64.getDecoder().decode(record)
        require(bytes.size in 29..4124)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, master(false), GCMParameterSpec(128, bytes, 0, 12))
        cipher.updateAAD(scope.toByteArray(Charsets.UTF_8))
        val clear = cipher.doFinal(bytes, 12, bytes.size - 12)
        return try { clear.toString(Charsets.UTF_8) } finally { clear.fill(0) }
    }

    private companion object { const val ALIAS = "hehs.inkcanvas.qiqi.assistant.v1" }
}

internal interface AssistantSettings {
    fun read(): String
    fun save(value: String)
}

internal class LocalAssistantSettings(context: Context, private val name: String = "profiles.v1") : AssistantSettings {
    private val prefs = context.applicationContext.getSharedPreferences("assistant", Context.MODE_PRIVATE)
    override fun read() = prefs.getString(name, "").orEmpty()
    override fun save(value: String) = prefs.edit().putString(name, value).apply()
}

/** Profile list and selection are loaded locally. Keys are decrypted only on the worker just before a send. */
internal class AssistantProfiles(private val settings: AssistantSettings, private val secrets: ProfileSecrets) {
    private data class Saved(val profile: ModelProfile, val encrypted: String)
    private val saved = linkedMapOf<String, Saved>()
    var active: ModelProfile? = null
        private set
    val all get() = saved.values.map { it.profile }

    init {
        val source = settings.read()
        if (source.isNotBlank()) runCatching {
            val root = JSONObject(source)
            val entries = root.getJSONArray("profiles")
            require(entries.length() <= LIMIT)
            for (i in 0 until entries.length()) {
                val item = entries.getJSONObject(i)
                val entry = ModelProfile(item.getString("id"), item.getString("name"), item.getString("endpoint"),
                    item.getString("model"), AssistantProtocol.valueOf(item.getString("protocol")))
                require(entry.id !in saved)
                saved[entry.id] = Saved(entry, item.getString("encrypted"))
            }
            active = saved[root.optString("active")]?.profile
        }.onFailure { saved.clear(); active = null }
    }

    private fun persist() {
        val array = JSONArray()
        saved.values.forEach { (profile, encrypted) ->
            array.put(obj("id" to profile.id, "name" to profile.name, "endpoint" to profile.endpoint,
                "model" to profile.model, "protocol" to profile.protocol.name, "encrypted" to encrypted))
        }
        settings.save(obj("profiles" to array, "active" to active?.id.orEmpty()).toString())
    }

    @Synchronized
    fun select(id: String?) {
        active = if (id == null) null else requireNotNull(saved[id]).profile
        persist()
    }

    fun hasKey(profile: ModelProfile) = saved[profile.id]?.let {
        it.profile.scope == profile.scope && it.encrypted.isNotEmpty()
    } ?: false

    fun key(profile: ModelProfile): String {
        val match = requireNotNull(saved[profile.id])
        require(match.profile == profile)
        if (match.encrypted.isEmpty()) return ""
        return secrets.unseal(profile.scope, match.encrypted).also { validateKey(it) }
    }

    /** null keeps the saved key only for an identical destination. An empty string explicitly forgets it. */
    @Synchronized
    fun upsert(profile: ModelProfile, replacement: String?) {
        val previous = saved[profile.id]
        require(previous != null || saved.size < LIMIT)
        profile.target()
        val encrypted = when {
            replacement == null -> {
                require(previous == null || previous.encrypted.isEmpty() || previous.profile.scope == profile.scope)
                previous?.encrypted.orEmpty()
            }
            replacement.isEmpty() -> ""
            else -> { validateKey(replacement); secrets.seal(profile.scope, replacement) }
        }
        saved[profile.id] = Saved(profile, encrypted)
        active = profile
        persist()
    }

    @Synchronized
    fun delete(id: String) {
        saved.remove(id)
        if (active?.id == id) active = null
        persist()
    }

    companion object { const val LIMIT = 16 }
}
