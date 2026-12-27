package hehs.inkcanvas.qiqi

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import java.io.DataInputStream
import java.io.File
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** File operations are serialized across readers. The IV also identifies the exact revision each reader saw. */
internal class PageInkStore(
    private val directory: () -> File,
    private val key: (create: Boolean) -> SecretKey,
    private val clock: () -> Long = System::currentTimeMillis
) {
    class Record(val target: PageInkTarget, internal var revision: ByteArray?)

    fun read(target: PageInkTarget): Pair<Record, PageInkDraft?> = synchronized(lock) {
        val now = clock()
        val dir = directory()
        prune(dir, now)
        val file = File(dir, target.name)
        if (!file.exists()) return@synchronized Record(target, null) to null
        require(file.length() in (IV + TAG + 1L)..(IV + TAG + PageInkTarget.MAX_BYTES).toLong())
        val bytes = file.readBytes()
        val cipher = Cipher.getInstance(CIPHER)
        cipher.init(Cipher.DECRYPT_MODE, key(false), GCMParameterSpec(TAG * 8, bytes, 0, IV))
        cipher.updateAAD(target.scope)
        val plain = cipher.doFinal(bytes, IV, bytes.size - IV)
        try {
            Record(target, bytes.copyOf(IV)) to target.decode(plain, now)
        } finally { plain.fill(0) }
    }

    /** There is no plaintext or in-memory replacement key when Android Keystore is unavailable. */
    fun write(record: Record, snapshot: PageInkSnapshot?) = synchronized(lock) {
        val target = record.target
        val dir = directory()
        val file = File(dir, target.name)
        if (file.exists()) {
            val iv = ByteArray(IV)
            DataInputStream(file.inputStream()).use { it.readFully(iv) }
            check(iv.contentEquals(record.revision))
        } else check(record.revision == null || snapshot == null)
        val now = clock()
        val plain = snapshot?.let { target.encode(it, now) }
        if (plain == null) {
            Files.deleteIfExists(file.toPath())
            record.revision = null
            return@synchronized
        }

        val cipher = try {
            Cipher.getInstance(CIPHER).apply {
                init(Cipher.ENCRYPT_MODE, key(true))
                updateAAD(target.scope)
            }
        } catch (error: Throwable) {
            plain.fill(0)
            throw error
        }
        val sealed = try { cipher.doFinal(plain) } finally { plain.fill(0) }
        val iv = cipher.iv
        check(iv.size == IV && sealed.size == plain.size + TAG)
        check(dir.isDirectory || dir.mkdirs())
        val temp = File(dir, target.name + ".tmp")
        try {
            temp.outputStream().use {
                it.write(iv)
                it.write(sealed)
                it.fd.sync()
            }
            Files.move(temp.toPath(), file.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
            record.revision = iv
        } finally { temp.delete() }
        prune(dir, now, file)
    }

    private fun prune(dir: File, now: Long, keep: File? = null) {
        if (!dir.exists()) return
        val files = checkNotNull(dir.listFiles())
        val active = files.filter { file ->
            if (!file.isFile || file == keep || !NAME.matches(file.name)) return@filter false
            if (file.name.endsWith(".tmp") || file.lastModified() < now - PageInkTarget.RETENTION) {
                Files.deleteIfExists(file.toPath())
                return@filter false
            }
            true
        }
        val remaining = LIMIT - if (keep == null) 0 else 1
        active.sortedByDescending { it.lastModified() }.drop(remaining).forEach { Files.deleteIfExists(it.toPath()) }
    }

    companion object {
        const val LIMIT = 5
        private const val ALIAS = "hehs.inkcanvas.qiqi.reader-ink-v1"
        private const val CIPHER = "AES/GCM/NoPadding"
        private const val IV = 12
        private const val TAG = 16
        private val NAME = Regex("[A-Za-z0-9_-]{43}\\.ink(?:\\.tmp)?")
        private val lock = Any()

        fun device(context: Context): PageInkStore {
            val app = context.applicationContext
            return PageInkStore({ File(checkNotNull(app.noBackupFilesDir), "reader-ink") }, ::master)
        }

        private fun master(create: Boolean): SecretKey {
            val keys = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
            val existing = keys.getKey(ALIAS, null)
            if (existing is SecretKey) return existing
            check(create && !keys.containsAlias(ALIAS))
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
    }
}
