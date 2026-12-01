// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.protocol

import com.google.gson.JsonParser
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Test
import org.junit.jupiter.params.ParameterizedTest
import org.junit.jupiter.params.provider.Arguments
import org.junit.jupiter.params.provider.MethodSource
import java.nio.file.Files
import java.nio.file.Path
import kotlin.io.path.name

/**
 * Round-trips the golden messages in docs/protocol-fixtures, which the .NET protocol
 * (designer app and Visual Studio extension) is tested against as well.
 */
class ProtocolFixturesTest {

    @ParameterizedTest(name = "{0}")
    @MethodSource("fixtures")
    fun `every fixture survives a decode-encode round trip`(location: String, line: String) {
        val message = Protocol.decode(line)
        assertFalse(message == null || message is UnknownMessage, "$location did not decode")
        val written = Protocol.encode(message!!)
        assertEquals(JsonParser.parseString(line), JsonParser.parseString(written), "$location changed in the round trip")
    }

    @Test
    fun `the fixtures use every message type`() {
        val declared = MessageTypes::class.java.declaredFields
            .filter { it.type == String::class.java }
            .map { it.isAccessible = true; it.get(null) as String }
            .toSortedSet()
        val used = fixtures().map { Protocol.decode(it.get()[1] as String)!!.type }.toSortedSet()
        assertEquals(declared, used)
    }

    companion object {
        private val directory: Path = Path.of(
            System.getProperty("mauiDesigner.protocolFixtures")
                ?: error("Run through Gradle, which sets mauiDesigner.protocolFixtures"),
        )

        @JvmStatic
        fun fixtures(): List<Arguments> =
            Files.list(directory).use { files -> files.filter { it.name.endsWith(".jsonl") }.sorted().toList() }
                .flatMap { file ->
                    Files.readAllLines(file).mapIndexedNotNull { index, line ->
                        line.takeIf { it.isNotBlank() }?.let { Arguments.of("${file.name}:${index + 1}", it) }
                    }
                }
    }
}
