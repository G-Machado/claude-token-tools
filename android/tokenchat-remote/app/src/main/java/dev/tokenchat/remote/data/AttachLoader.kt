package dev.tokenchat.remote.data

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.OpenableColumns
import android.util.Base64
import java.io.ByteArrayOutputStream

/** A content Uri (picker or share sheet) into an [Attachment]; images past [AttachRules] are scaled and re-encoded as JPEG. */
object AttachLoader {
    class Refused(message: String) : Exception(message)

    fun load(ctx: Context, uri: Uri): Attachment {
        val cr = ctx.contentResolver
        val name = runCatching {
            cr.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c -> if (c.moveToFirst()) c.getString(0) else null }
        }.getOrNull() ?: uri.lastPathSegment ?: "file"
        val mime = cr.getType(uri) ?: guess(name)
        if (!(mime.startsWith("image/") || mime == "application/pdf" || mime.startsWith("text/")))
            throw Refused("$name: only images, PDFs and text files")
        val raw = cr.openInputStream(uri)?.use { it.readBytes() } ?: throw Refused("$name: could not be read")
        val (data, outMime, outName) = if (AttachRules.isImage(mime)) shrink(raw, mime, name) else Triple(raw, mime, name)
        if (data.size > AttachRules.FILE_MAX_BYTES) throw Refused("$outName is over ${AttachRules.FILE_MAX_BYTES shr 20} MB")
        return Attachment(outName, outMime, Base64.encodeToString(data, Base64.NO_WRAP), data.size)
    }

    private fun shrink(raw: ByteArray, mime: String, name: String): Triple<ByteArray, String, String> {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(raw, 0, raw.size, bounds)
        val (w, h) = bounds.outWidth to bounds.outHeight
        if (w <= 0 || h <= 0) throw Refused("$name: not an image the phone can read")
        if (AttachRules.fitWithin(w, h) == (w to h) && raw.size <= AttachRules.IMAGE_MAX_BYTES) return Triple(raw, mime, name)
        val decoded = BitmapFactory.decodeByteArray(raw, 0, raw.size, BitmapFactory.Options().apply { inSampleSize = AttachRules.sampleSize(w, h) })
            ?: throw Refused("$name: not an image the phone can read")
        val (tw, th) = AttachRules.fitWithin(decoded.width, decoded.height)
        val scaled = if (tw == decoded.width && th == decoded.height) decoded else Bitmap.createScaledBitmap(decoded, tw, th, true)
        val out = ByteArrayOutputStream()
        scaled.compress(Bitmap.CompressFormat.JPEG, 88, out)
        return Triple(out.toByteArray(), "image/jpeg", name.substringBeforeLast('.') + ".jpg")
    }

    private fun guess(name: String) = when (name.substringAfterLast('.', "").lowercase()) {
        "png" -> "image/png"; "jpg", "jpeg" -> "image/jpeg"; "webp" -> "image/webp"; "gif" -> "image/gif"
        "pdf" -> "application/pdf"; else -> "text/plain"
    }
}
