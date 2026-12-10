// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class SemVerTest {
    private fun v(text: String) = checkNotNull(SemVer.parse(text)) { text }

    @Test
    fun `parses releases, pre-releases, build metadata and a leading v`() {
        assertEquals("1.2.3", v("v1.2.3").toString())
        assertEquals(listOf("beta", "1"), v("0.2.0-beta.1").preRelease)
        assertTrue(v("0.2.0-beta.1").isPreRelease)
        assertEquals(v("1.0.0"), v("1.0.0+build.5"))
        assertTrue(v("0.0.0-dev").isDevelopmentBuild)
        assertFalse(v("0.1.0").isDevelopmentBuild)
        listOf(null, "", "1.2", "1.2.3.4", "01.2.3", "1.2.3-", "1.2.3-01", "x1.2.3", "1.2.3 beta").forEach {
            assertNull(SemVer.parse(it), "$it")
        }
    }

    @Test
    fun `orders as Semantic Versioning 2 says`() {
        // The specification's own example, in ascending order.
        val ordered = listOf(
            "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2",
            "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.1.0", "2.0.0", "10.0.0",
        ).map(::v)
        assertEquals(ordered, ordered.shuffled(java.util.Random(7)).sorted())
        for (i in 1 until ordered.size) assertTrue(ordered[i - 1] < ordered[i], "${ordered[i - 1]} < ${ordered[i]}")
        assertTrue(v("0.2.0") > v("0.2.0-beta.1"))
        assertTrue(v("0.0.0-dev") < v("0.1.0"))
        assertEquals(0, v("1.0.0+a").compareTo(v("1.0.0+b")))
    }
}
