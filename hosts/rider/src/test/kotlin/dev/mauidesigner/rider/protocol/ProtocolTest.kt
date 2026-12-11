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
        val ready = JsonParser.parseString(Protocol.encode(HostReady("rider", null))).asJsonObject
        assertEquals(setOf("type", "host"), ready.keySet())
        val built = JsonParser.parseString(Protocol.encode(ProjectBuilt("/a.csproj", true))).asJsonObject
        assertEquals(setOf("type", "projectFile", "succeeded"), built.keySet())
        val reveal = JsonParser.parseString(Protocol.encode(RevealSymbol(null, Symbol("A.B")))).asJsonObject
        assertEquals(setOf("type", "symbol"), reveal.keySet())
        assertEquals(setOf("typeName"), reveal["symbol"].asJsonObject.keySet())
    }

    @Test
    fun `binding diagnostics are written with their source range`() {
        val json = JsonParser.parseString(
            Protocol.encode(Diagnostics(listOf(BindingDiagnostic("UnknownMember", "error", "m", 3, 9)))),
        ).asJsonObject
        val item = json["bindingDiagnostics"].asJsonArray.single().asJsonObject
        assertEquals(setOf("code", "severity", "message", "sourceRange"), item.keySet())
        assertEquals(3, item["sourceRange"].asJsonObject["start"].asInt)
        assertEquals(9, item["sourceRange"].asJsonObject["end"].asInt)
    }

    @Test
    fun `a reveal without a symbol is not understood, diagnostics without a list clear`() {
        assertEquals(UnknownMessage(MessageTypes.REVEAL_SYMBOL), Protocol.decode("""{"type":"designer.revealSymbol","projectFile":"/a.csproj"}"""))
        assertEquals(Diagnostics(emptyList()), Protocol.decode("""{"type":"designer.diagnostics"}"""))
        assertEquals(UnknownMessage(MessageTypes.UNHANDLED_KEY), Protocol.decode("""{"type":"designer.unhandledKey"}"""))
    }

    @Test
    fun `source type names drop nesting markers and generic arity`() {
        assertEquals("App.ViewModels.MainViewModel", DesignerSymbols.sourceTypeName("App.ViewModels.MainViewModel"))
        assertEquals("App.Models.Product.Dimensions", DesignerSymbols.sourceTypeName("App.Models.Product+Dimensions"))
        assertEquals("App.Box", DesignerSymbols.sourceTypeName("App.Box`1"))
        assertEquals("App.Outer.Inner", DesignerSymbols.sourceTypeName("App.Outer`2+Inner`1"))
        assertEquals("Global", DesignerSymbols.sourceTypeName("Global"))
    }

    @Test
    fun `member candidates are the source member, then the member, without blanks or repeats`() {
        val command = Symbol("A.Vm", memberName = "SaveCommand", sourceMemberName = "SaveAsync", sourceMemberKind = SymbolKinds.METHOD)
        assertEquals(listOf("SaveAsync", "SaveCommand"), DesignerSymbols.memberCandidates(command))
        assertEquals(listOf("Title"), DesignerSymbols.memberCandidates(Symbol("A.Vm", memberName = "Title", sourceMemberName = " ")))
        assertEquals(listOf("Name"), DesignerSymbols.memberCandidates(Symbol("A.Vm", memberName = "Name", sourceMemberName = "Name")))
        assertEquals(emptyList<String>(), DesignerSymbols.memberCandidates(Symbol("A.Vm")))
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
    fun `a hierarchy snapshot without structure fields offers no structure commands`() {
        val line = """{"type":"designer.hierarchyChanged","hierarchyItems":[{"elementId":"e3","displayName":"Button",""" +
            """"depth":1,"childCount":0,"isSelected":false,"canDelete":true}]}"""
        val message = Protocol.decode(line) as HierarchyChanged
        val row = message.items.single()
        assertNull(row.name)
        assertFalse(row.canWrap || row.canUnwrap || row.canEditGridRows || row.canDeleteGridColumn)
        assertEquals(emptyList<WrapContainer>(), message.wrapContainers)
    }

    @Test
    fun `an unselected row's menu offers what applies to it, not to the previous selection`() {
        val previous = selection.copy(
            elementId = "border-1", canUnwrap = true, wrapContainers = containers,
            canEditGridRows = true, canEditGridColumns = true, canDeleteGridRow = true,
        )
        val label = HierarchyItem("label-1", "grid-1", "Label", 1, 0, false, true, false, true, canWrap = true)

        val commands = StructureCommands.forRow(label, previous, containers)

        assertFalse(commands.canUnwrap || commands.canEditGridRows || commands.canDeleteGridRow)
        assertEquals(containers, commands.wrapContainers)
        assertEquals(emptyList<WrapContainer>(), StructureCommands.forRow(label.copy(canWrap = false), previous, containers).wrapContainers)
    }

    @Test
    fun `a row of a multiple selection keeps it and offers the selection's commands`() {
        val several = selection.copy(selectionCount = 2, elementId = null, wrapContainers = containers.take(1))
        val row = HierarchyItem("label-1", "grid-1", "Label", 1, 0, true, true, false, true, canWrap = true, canUnwrap = true)

        assertTrue(StructureCommands.keepsSelection(row, several))
        assertFalse(StructureCommands.keepsSelection(row, selection))
        val commands = StructureCommands.forRow(row, several, containers)
        assertFalse(commands.canUnwrap)
        assertEquals(containers.take(1), commands.wrapContainers)
        assertTrue(StructureCommands.forRow(row, selection, containers).canUnwrap)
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

        private val containers = listOf(
            WrapContainer("Microsoft.Maui.Controls.Grid", "Grid"),
            WrapContainer("Microsoft.Maui.Controls.Border", "Border"),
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
            HostReady("rider", "/p/MainPage.xaml", listOf(HostFeatures.REQUEST_BUILD, HostFeatures.REVEAL_SYMBOL, HostFeatures.DIAGNOSTICS)),
            HostReady("rider", "/p/MainPage.xaml", emptyList()),
            ProjectBuilt("/work/App/App.csproj", true),
            ProjectBuilt("/work/App/App.csproj", false, "Build failed: 2 errors."),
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
            ProjectInfo("/work/App/App.csproj"),
            ProjectInfo(
                "/work/App/App.csproj",
                assemblyPath = "/work/App/obj/Debug/net10.0-maccatalyst/App.dll",
                targetFramework = "net10.0-maccatalyst",
                referencePaths = listOf("/work/App/bin/Debug/net10.0-maccatalyst"),
            ),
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
            HierarchyChanged(
                listOf(HierarchyItem(
                    "e2", "root", "Border", 1, 1, false, true, false, true, name = "Card",
                    canWrap = true, canUnwrap = true, canEditGridRows = true, canEditGridColumns = true, canDeleteGridRow = true,
                )),
                listOf(WrapContainer("Microsoft.Maui.Controls.Grid", "Grid")),
            ),
            HostCommand(Commands.SELECT_PARENT),
            HostCommand(Commands.BRING_TO_FRONT),
            DesignerClosed("0123abcd", "<ContentPage />"),
            DesignerClosed("0123abcd", null),
            DesignerError("Boom"),
            DesignerError("Wrap in: no room", Commands.WRAP_IN),
            RevealSource(96, 131),
            RequestBuild("/work/App/App.csproj"),
            RevealSymbol(
                "/work/App/App.csproj",
                Symbol("App.ViewModels.MainViewModel", "App", "SaveCommand", "SaveAsync", SymbolKinds.METHOD),
            ),
            RevealSymbol(null, Symbol("App.Models.Product+Dimensions")),
            Diagnostics(listOf(
                BindingDiagnostic("UnknownMember", "error", "Text: 'Nmae' is not a public property of MainViewModel.", 118, 138),
                BindingDiagnostic("MissingDataType", "info", "The page has no x:DataType.", 0, 96),
            )),
            Diagnostics(emptyList()),
            UnhandledKey(0x53, control = true, shift = false, alt = false),
            UnhandledKey(0x74, control = false, shift = true, alt = true),
        )
    }
}
