// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class TextDiffTest {
    private fun apply(old: String, new: String): String {
        val r = TextDiff.minimalReplacement(old, new) ?: return old
        return old.substring(0, r.start) + r.replacement + old.substring(r.oldEnd)
    }

    @Test
    fun `equal texts need no replacement`() = assertNull(TextDiff.minimalReplacement("abc", "abc"))

    @Test
    fun `replacement covers only the changed middle`() {
        assertEquals(TextReplacement(6, 7, "XY"), TextDiff.minimalReplacement("<Grid>1</Grid>", "<Grid>XY</Grid>"))
        listOf(
            "" to "abc", "abc" to "", "abc" to "abXc", "aaa" to "aaaa", "abab" to "ab", "<a/>" to "<b/>",
            "x😀y" to "x😃y", "😀" to "😀😀",
        ).forEach { (old, new) -> assertEquals(new, apply(old, new), "$old -> $new") }
    }
}
