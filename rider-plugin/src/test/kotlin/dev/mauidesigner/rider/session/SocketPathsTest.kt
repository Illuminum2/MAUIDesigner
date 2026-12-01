// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.nio.file.Paths

class SocketPathsTest {
    @Test
    fun `uses the temp dir when short enough`() {
        val path = SocketPaths.create("/var/folders/ab/T/")
        assertEquals(Paths.get("/var/folders/ab/T"), path.parent)
        assertTrue(path.fileName.toString().matches(Regex("mauid-[0-9a-f]{8}\\.sock")))
    }

    @Test
    fun `falls back to tmp for long temp dirs`() {
        val path = SocketPaths.create("/" + "x".repeat(120))
        assertEquals(Paths.get("/tmp"), path.parent)
        assertTrue(SocketPaths.fits(path))
    }

    @Test
    fun `names are random`() = assertNotEquals(SocketPaths.create("/tmp"), SocketPaths.create("/tmp"))
}
