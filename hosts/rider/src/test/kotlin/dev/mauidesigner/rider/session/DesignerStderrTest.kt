// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class DesignerStderrTest {
    @Test
    fun `the NSLog prefix is removed`() {
        assertEquals(
            "Unhandled exception: boom",
            DesignerStderr.clean("2026-12-09 22:48:51.564 MauiDesignerProjectHost[81301:741668] Unhandled exception: boom"),
        )
        assertEquals("plain line", DesignerStderr.clean("plain line"))
    }

    @Test
    fun `timings and platform chatter are noise, failures are not`() {
        assertTrue(DesignerStderr.isNoise("[DesignerPerformance] MISS structural-rematerialization 59.09 ms / 50 ms"))
        assertTrue(DesignerStderr.isNoise("You've implemented -[<UIApplicationDelegate> application:performFetchWithCompletionHandler:], but"))
        assertTrue(DesignerStderr.isNoise("   "))
        assertFalse(DesignerStderr.isNoise("Unhandled exception. System.InvalidOperationException: boom"))
    }

    @Test
    fun `exit codes are explained`() {
        assertTrue(DesignerStderr.exitMessage(143).contains("stopped"))
        assertTrue(DesignerStderr.exitMessage(139).contains("segmentation fault"))
        assertTrue(DesignerStderr.exitMessage(3).contains("exit code 3"))
    }

    @Test
    fun `the summary keeps the exception message, not the stack frames`() {
        val crash = listOf(
            "Unhandled exception. System.TypeInitializationException: The type initializer threw",
            "   at MauiDesigner.ProjectHost.Program.Main(String[] args)",
            "--- End of stack trace from previous location ---",
            "Method `ObjCRuntime.RegistrarHelper.Register' is inaccessible from method `<Module>..cctor()'",
            "   at <Module>..cctor()",
        )
        assertEquals(listOf(crash[0], crash[3]), DesignerStderr.summary(crash))
        assertEquals(listOf("   at A()"), DesignerStderr.summary(listOf("   at A()")))
        assertEquals("x".repeat(9) + "…", DesignerStderr.summary(listOf("x".repeat(30)), maxLength = 10).single())
    }
}
