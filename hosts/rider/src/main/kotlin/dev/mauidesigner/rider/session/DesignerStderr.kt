// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.session

/** Turns the designer's stderr and exit code into something worth showing the user. */
object DesignerStderr {
    /** NSLog's prefix on macOS: `2026-12-09 22:48:51.564 MauiDesigner[81301:741668] `. */
    private val nsLogPrefix = Regex("""^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d+ \S+\[\d+:[0-9a-fA-F]+] """)

    /** Debug-build timings and platform chatter that say nothing about a failure. */
    private val noise = listOf(
        "[DesignerPerformance]",
        "You've implemented -[<UIApplicationDelegate>",
    )

    fun clean(line: String): String = line.replaceFirst(nsLogPrefix, "")

    fun isNoise(line: String): Boolean = line.isBlank() || noise.any { line.startsWith(it) }

    /** .NET stack frames, which crowd out the exception message that says what went wrong. */
    private fun isStackFrame(line: String): Boolean = line.trimStart().let {
        it.startsWith("at ") || it.startsWith("--- End of ")
    }

    /**
     * The last [max] lines of [tail] without stack frames (all of them when that leaves nothing),
     * each cut to [maxLength] characters: what a crash banner has room for.
     */
    fun summary(tail: List<String>, max: Int = 4, maxLength: Int = 200): List<String> =
        tail.filterNot(::isStackFrame).ifEmpty { tail }.takeLast(max)
            .map { if (it.length > maxLength) it.take(maxLength - 1) + "…" else it }

    fun exitMessage(exitCode: Int): String = when (exitCode) {
        // 128 + the signal number.
        130, 143 -> "The MAUI Designer was stopped (exit code $exitCode)."
        137 -> "The MAUI Designer was killed (exit code 137), possibly because the system ran out of memory."
        134 -> "The MAUI Designer crashed (abort, exit code 134)."
        139 -> "The MAUI Designer crashed (segmentation fault, exit code 139)."
        else -> "The MAUI Designer stopped unexpectedly (exit code $exitCode)."
    }
}
