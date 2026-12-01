// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

/** Replace `old[start, oldEnd)` with [replacement] to obtain the new text. */
data class TextReplacement(val start: Int, val oldEnd: Int, val replacement: String)

object TextDiff {
    /**
     * The smallest single replacement (common prefix and suffix removed) turning [old]
     * into [new], so a designer edit does not reset carets and folding in text editors.
     * Returns null when the texts are equal.
     */
    fun minimalReplacement(old: CharSequence, new: String): TextReplacement? {
        if (old.length == new.length && old.toString() == new) return null
        val max = minOf(old.length, new.length)
        var prefix = 0
        while (prefix < max && old[prefix] == new[prefix]) prefix++
        var suffix = 0
        while (suffix < max - prefix && old[old.length - 1 - suffix] == new[new.length - 1 - suffix]) suffix++
        // Never split a surrogate pair.
        if (prefix > 0 && Character.isHighSurrogate(new[prefix - 1])) prefix--
        if (suffix > 0 && Character.isLowSurrogate(new[new.length - suffix])) suffix--
        return TextReplacement(prefix, old.length - suffix, new.substring(prefix, new.length - suffix))
    }
}
