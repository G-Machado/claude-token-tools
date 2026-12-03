package dev.tokenchat.remote.data

/** A file going out with the next prompt, already base64 (what the `send` op carries). */
data class Attachment(val name: String, val mime: String, val b64: String, val bytes: Int)

/** Pure sizing rules, mirrored from the PC's Attachments (images are re-encoded past these on the phone, so uploads stay small). */
object AttachRules {
    /** The PC scales any image to this edge anyway; anything larger is upload waste. */
    const val IMAGE_MAX_EDGE = 1568
    const val IMAGE_MAX_BYTES = 3_750_000
    const val FILE_MAX_BYTES = 5 shl 20
    /** OkHttp refuses a frame once its queue passes 16 MiB; base64 is 4/3, so 10 MB raw stays under it. */
    const val TOTAL_MAX_BYTES = 10 shl 20
    const val MAX_FILES = 8

    val accepted = arrayOf("image/*", "application/pdf", "text/*")

    fun fitWithin(w: Int, h: Int, max: Int = IMAGE_MAX_EDGE): Pair<Int, Int> {
        val edge = maxOf(w, h)
        if (edge <= max) return w to h
        val k = max.toDouble() / edge
        return maxOf(1, Math.round(w * k).toInt()) to maxOf(1, Math.round(h * k).toInt())
    }

    /** Largest power-of-two decode step that keeps the long edge at or above [max] (the final scale does the rest). */
    fun sampleSize(w: Int, h: Int, max: Int = IMAGE_MAX_EDGE): Int {
        var s = 1
        while (maxOf(w, h) / (s * 2) >= max) s *= 2
        return s
    }

    /** Null when [next] may join [have]; else the reason it may not. */
    fun refuse(have: List<Attachment>, next: Attachment): String? = when {
        have.size >= MAX_FILES -> "At most $MAX_FILES files per message"
        next.bytes > FILE_MAX_BYTES -> "${next.name} is over ${FILE_MAX_BYTES shr 20} MB"
        have.sumOf { it.bytes } + next.bytes > TOTAL_MAX_BYTES -> "Over ${TOTAL_MAX_BYTES shr 20} MB in one message"
        else -> null
    }

    /** Images the phone can re-encode; GIF passes through as it is (re-encoding would drop the animation). */
    fun isImage(mime: String) = mime.startsWith("image/") && mime != "image/gif"
}
