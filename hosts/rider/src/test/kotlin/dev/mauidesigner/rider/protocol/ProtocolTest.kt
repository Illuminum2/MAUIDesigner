// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.protocol

import com.google.gson.JsonArray
import com.google.gson.JsonObject
import com.google.gson.JsonParser
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.params.ParameterizedTest
import org.junit.jupiter.params.provider.MethodSource

class ProtocolTest {

    @ParameterizedTest(name = "{0}")
    @MethodSource("allMessages")
    fun `every message survives an encode-decode round trip`(message: Message) {
        val line = Protocol.encode(message)
        assertFalse(line.contains('\n'), "one message per line")
        assertEquals(message.type, JsonParser.parseString(line).asJsonObject["type"].asString)
        assertEquals(message, Protocol.decode(line))
    }

    @Test
    fun `allMessages covers every message type`() {
        val types = allMessages().map { it.type }.toSet()
        val declared = MessageTypes::class.java.declaredFields
            .filter { it.type == String::class.java }
            .map { it.isAccessible = true; it.get(null) as String }
            .toSet()
        assertEquals(declared, types)
    }

    @Test
    fun `nulls are omitted when writing`() {
        val json = JsonParser.parseString(Protocol.encode(HostCommand("copy"))).asJsonObject
        assertEquals(setOf("type", "command"), json.keySet())
        val load = JsonParser.parseString(Protocol.encode(DocumentLoad("<a/>", null))).asJsonObject
        assertEquals(setOf("type", "xaml"), load.keySet())
    }

    @Test
    fun `decodes explicit nulls and unknown fields`() {
        val line = """{"type":"document.changed","xaml":"<ContentPage/>","requestId":null,"revision":7,""" +
            """"command":null,"textInputFocused":null,"toolboxItems":null,"selection":null,"future":{"x":1}}"""
        assertEquals(DocumentChanged("<ContentPage/>", 7), Protocol.decode(line))
    }

    @Test
    fun `decodes a selection snapshot with missing optional fields`() {
        val line = """{"type":"designer.selectionChanged","selection":{"selectionCount":1,"elementId":"e1",""" +
            """"displayName":"Label","properties":[{"name":"Text","value":null,"valueType":"System.String",""" +
            """"category":"Common","isReadOnly":false,"enumValues":null}],"canUndo":true}}"""
        val message = Protocol.decode(line) as SelectionChanged
        assertEquals("e1", message.selection.elementId)
        assertNull(message.selection.properties.single().value)
        assertNull(message.selection.properties.single().enumValues)
        assertNull(message.selection.properties.single().isSet)
        assertNull(message.selection.properties.single().defaultValue)
        assertTrue(message.selection.canUndo)
        assertFalse(message.selection.canPaste)
    }

    @Test
    fun `decodes whether a property is set and its default`() {
        val line = """{"type":"designer.selectionChanged","selection":{"selectionCount":1,"elementId":"e1",""" +
            """"displayName":"Grid","properties":[{"name":"IsVisible","valueType":"System.Boolean",""" +
            """"isSet":false,"defaultValue":"True"},{"name":"Padding","value":"24","isSet":true}]}}"""
        val (visible, padding) = (Protocol.decode(line) as SelectionChanged).selection.properties
        assertEquals(false, visible.isSet)
        assertEquals("True", visible.defaultValue)
        assertEquals(true, padding.isSet)
        assertNull(padding.defaultValue)
    }

    @Test
    fun `a selection snapshot without structure fields offers no structure commands`() {
        val line = """{"type":"designer.selectionChanged","selection":{"selectionCount":1,"elementId":"e3",""" +
            """"displayName":"Button","properties":[],"canDelete":true}}"""
        val selection = (Protocol.decode(line) as SelectionChanged).selection
        assertTrue(selection.canDelete)
        assertFalse(selection.canUnwrap || selection.canEditGridRows || selection.canEditGridColumns)
        assertFalse(selection.canDeleteGridRow || selection.canDeleteGridColumn)
        assertEquals(emptyList<WrapContainer>(), selection.wrapContainers)
    }

    @Test
    fun `unknown types and malformed lines are ignored`() {
        assertEquals(UnknownMessage("designer.somethingNew"), Protocol.decode("""{"type":"designer.somethingNew","a":1}"""))
        assertNull(Protocol.decode(""))
        assertNull(Protocol.decode("not json"))
        assertNull(Protocol.decode("[1,2]"))
        assertNull(Protocol.decode("""{"xaml":"no type"}"""))
        assertNull(Protocol.decode("""{"type":"document.changed","xaml":"""))
    }

    @Test
    fun `manifests push forwards the CLI body verbatim`() {
        val body = JsonParser.parseString(
            """{"target":"net10.0-maccatalyst","manifests":[{"package":"P","xmlns":{"uri":"http://p"}}],""" +
                """"assemblies":[{"path":"/a.dll","package":"P","isRoot":true}],"startupMethods":[],"diagnostics":[]}""",
        ).asJsonObject
        val json = JsonParser.parseString(Protocol.encode(ManifestsPush(body))).asJsonObject
        assertEquals("manifests.push", json["type"].asString)
        json.remove("type")
        assertEquals(body, json)
    }

    @Test
    fun `xaml with quotes, newlines and non-ASCII text stays intact`() {
        val xaml = "<Label Text=\"Grüße &amp; \\\"quotes\\\"\"\r\n\t/> <!-- 🎨 -->"
        val decoded = Protocol.decode(Protocol.encode(DocumentLoad(xaml, "/tmp/a b.xaml"))) as DocumentLoad
        assertEquals(xaml, decoded.xaml)
    }

    companion object {
        private val selection = SelectionSnapshot(
            selectionCount = 1,
            elementId = "element-1",
            displayName = "Button",
            properties = listOf(
                PropertySnapshot("Text", "Click", "System.String", "Common", false, null),
                PropertySnapshot("HorizontalOptions", "Center", "Microsoft.Maui.Controls.LayoutOptions", "Layout", false, listOf("Start", "Center", "End", "Fill")),
                PropertySnapshot("Id", null, "System.Guid", "Misc", true, null),
            ),
            canUndo = true, canRedo = false, canCopy = true, canCut = true, canPaste = false, canDuplicate = true, canDelete = true,
        )

        private val manifests = JsonObject().apply {
            addProperty("target", "net10.0-maccatalyst")
            add("manifests", JsonArray())
            add("assemblies", JsonArray())
            add("startupMethods", JsonArray())
            add("diagnostics", JsonArray().apply { add(JsonObject().apply { addProperty("package", "X"); addProperty("message", "m") }) })
        }

        @JvmStatic
        fun allMessages(): List<Message> = listOf(
            HostReady("rider", "/p/MainPage.xaml"),
            HostReady("rider", null),
            DocumentLoad("<ContentPage />", "/p/MainPage.xaml"),
            DocumentApplied(42),
            ManifestsPush(manifests),
            HostCommand("insertControl", controlType = "Microsoft.Maui.Controls.Button"),
            HostCommand("setProperty", elementId = "e1", propertyName = "Text", value = "Hi"),
            HostCommand("setProperty", elementId = "e1", propertyName = "Text", value = null),
            HostCommand("reparentElement", elementId = "e1", value = "e0"),
            HostCommand("zoomFit"),
            HostCommand("selectAt", offset = 128),
            HostCommand(Commands.WRAP_IN, controlType = "Microsoft.Maui.Controls.VerticalStackLayout"),
            HostCommand(Commands.INSERT_ROW_BELOW),
            HostClose("0123abcd"),
            HostActivate,
            DesignerReady,
            ManifestsRequest,
            DocumentChanged("<ContentPage />", 3),
            DocumentChanged(null, null),
            FocusChanged(true),
            ToolboxChanged(listOf(ToolboxItem("Microsoft.Maui.Controls.Button", "Button", "Input"))),
            SelectionChanged(selection),
            SelectionChanged(selection.copy(selectionCount = 0, elementId = null, properties = emptyList())),
            SelectionChanged(selection.copy(
                canUnwrap = true,
                wrapContainers = listOf(WrapContainer("Microsoft.Maui.Controls.Grid", "Grid")),
                canEditGridRows = true, canEditGridColumns = true, canDeleteGridRow = true,
            )),
            HierarchyChanged(listOf(
                HierarchyItem("root", null, "ContentPage", 0, 1, false, false, false, false),
                HierarchyItem("e1", "root", "Button", 1, 0, true, false, true, true),
            )),
            DesignerClosed("0123abcd", "<ContentPage />"),
            DesignerClosed("0123abcd", null),
            DesignerError("Boom"),
            RevealSource(96, 131),
        )
    }
}
