// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.project

import java.io.Reader
import java.io.StringReader
import java.nio.file.Files
import java.nio.file.Path
import java.util.concurrent.ConcurrentHashMap
import javax.xml.stream.XMLInputFactory
import javax.xml.stream.XMLStreamConstants
import javax.xml.stream.XMLStreamException
import kotlin.io.path.extension
import kotlin.io.path.getLastModifiedTime
import kotlin.io.path.isDirectory
import kotlin.io.path.isRegularFile
import kotlin.io.path.listDirectoryEntries

/**
 * Decides whether a `.xaml` file belongs to a .NET MAUI project: the nearest `.csproj`
 * has `<UseMaui>true</UseMaui>`, or the root element is in the MAUI XML namespace.
 */
object MauiProjectDetector {
    const val MAUI_NAMESPACE = "http://schemas.microsoft.com/dotnet/2021/maui"

    private val useMaui = Regex("<UseMaui>\\s*true\\s*</UseMaui>", RegexOption.IGNORE_CASE)
    private val projectCache = ConcurrentHashMap<Path, Pair<Long, Boolean>>()

    fun isMauiXaml(xaml: Path, head: () -> String?): Boolean {
        if (!xaml.extension.equals("xaml", ignoreCase = true)) return false
        val project = findProjectFile(xaml)
        if (project != null && isMauiProject(project)) return true
        return head()?.let(::hasMauiRootElement) == true
    }

    /** The nearest `.csproj` above [file]; among several, one with `UseMaui` wins. */
    fun findProjectFile(file: Path): Path? {
        var dir = file.toAbsolutePath().parent
        while (dir != null) {
            val projects = try {
                if (dir.isDirectory()) dir.listDirectoryEntries("*.csproj").filter { it.isRegularFile() }.sorted() else emptyList()
            } catch (_: Exception) {
                emptyList()
            }
            if (projects.isNotEmpty()) return projects.firstOrNull(::isMauiProject) ?: projects.first()
            dir = dir.parent
        }
        return null
    }

    fun isMauiProject(csproj: Path): Boolean {
        return try {
            val stamp = csproj.getLastModifiedTime().toMillis()
            projectCache[csproj]?.takeIf { it.first == stamp }?.second
                ?: useMaui.containsMatchIn(Files.readString(csproj)).also { projectCache[csproj] = stamp to it }
        } catch (_: Exception) {
            false
        }
    }

    fun hasMauiRootElement(xaml: String): Boolean = rootNamespace(StringReader(xaml)) == MAUI_NAMESPACE

    /** Namespace URI of the first element, or null if there is none or the prolog is broken. */
    fun rootNamespace(reader: Reader): String? {
        val factory = XMLInputFactory.newFactory().apply {
            setProperty(XMLInputFactory.IS_NAMESPACE_AWARE, true)
            setProperty(XMLInputFactory.SUPPORT_DTD, false)
            setProperty(XMLInputFactory.IS_SUPPORTING_EXTERNAL_ENTITIES, false)
        }
        return try {
            val stream = factory.createXMLStreamReader(reader)
            try {
                while (stream.hasNext()) {
                    if (stream.next() == XMLStreamConstants.START_ELEMENT) return stream.namespaceURI
                }
                null
            } finally {
                stream.close()
            }
        } catch (_: XMLStreamException) {
            null
        }
    }
}
