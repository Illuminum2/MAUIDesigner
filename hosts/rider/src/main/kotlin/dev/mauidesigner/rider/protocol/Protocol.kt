// SPDX-License-Identifier: GPL-3.0-only
// Host <-> designer messages, see docs/PROTOCOL.md section 3.
package dev.mauidesigner.rider.protocol

import com.google.gson.GsonBuilder
import com.google.gson.JsonArray
import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.google.gson.JsonParser

object MessageTypes {
    // Host -> designer
    const val HOST_READY = "host.ready"
    const val DOCUMENT_LOAD = "document.load"
    const val DOCUMENT_APPLIED = "document.applied"
    const val MANIFESTS_PUSH = "manifests.push"
    const val HOST_COMMAND = "host.command"
    const val HOST_CLOSE = "host.close"
    const val HOST_ACTIVATE = "host.activate"
    const val PROJECT_INFO = "project.info"
    const val PROJECT_BUILT = "project.built"

    // Designer -> host
    const val DESIGNER_READY = "designer.ready"
    const val MANIFESTS_REQUEST = "manifests.request"
    const val DOCUMENT_CHANGED = "document.changed"
    const val FOCUS_CHANGED = "designer.focusChanged"
    const val TOOLBOX_CHANGED = "designer.toolboxChanged"
    const val SELECTION_CHANGED = "designer.selectionChanged"
    const val HIERARCHY_CHANGED = "designer.hierarchyChanged"
    const val DESIGNER_CLOSED = "designer.closed"
    const val DESIGNER_ERROR = "designer.error"
    const val REVEAL_SOURCE = "designer.revealSource"
    const val REQUEST_BUILD = "designer.requestBuild"
    const val REVEAL_SYMBOL = "designer.revealSymbol"
    const val DIAGNOSTICS = "designer.diagnostics"
    const val UNHANDLED_KEY = "designer.unhandledKey"
}

/** The optional designer requests a host lists in `host.ready`'s `features` (PROTOCOL.md section 8). */
object HostFeatures {
    /** The host builds the project on `designer.requestBuild` and answers `project.built`. */
    const val REQUEST_BUILD = "requestBuild"

    /** The host navigates to ViewModel symbols on `designer.revealSymbol`. */
    const val REVEAL_SYMBOL = "revealSymbol"

    /** The host wants the document's binding problems as `designer.diagnostics`. */
    const val DIAGNOSTICS = "diagnostics"

    /** The host runs its own action for the keys the designer leaves (`designer.unhandledKey`). */
    const val UNHANDLED_KEYS = "unhandledKeys"
}

sealed interface Message {
    val type: String
}

// ---- Host -> designer -------------------------------------------------------

/** [features]: the [HostFeatures] the host handles; without them the designer offers none. */
data class HostReady(val host: String, val fileName: String?, val features: List<String>? = null) : Message {
    override val type get() = MessageTypes.HOST_READY
}

data class DocumentLoad(val xaml: String, val fileName: String?) : Message {
    override val type get() = MessageTypes.DOCUMENT_LOAD
}

data class DocumentApplied(val revision: Long) : Message {
    override val type get() = MessageTypes.DOCUMENT_APPLIED
}

/** [body] is the manifest CLI output (`target`, `manifests`, `assemblies`, ...), forwarded verbatim. */
data class ManifestsPush(val body: JsonObject) : Message {
    override val type get() = MessageTypes.MANIFESTS_PUSH
}

data class HostCommand(
    val command: String,
    val controlType: String? = null,
    val elementId: String? = null,
    val propertyName: String? = null,
    val value: String? = null,
    val offset: Int? = null,
) : Message {
    override val type get() = MessageTypes.HOST_COMMAND
}

data class HostClose(val requestId: String) : Message {
    override val type get() = MessageTypes.HOST_CLOSE
}

data object HostActivate : Message {
    override val type get() = MessageTypes.HOST_ACTIVATE
}

/**
 * Where the document's project is built, so the designer can read its ViewModels. Only
 * [projectFile] is required: without [assemblyPath] the designer looks under the project's `obj/`.
 */
data class ProjectInfo(
    val projectFile: String,
    val assemblyPath: String? = null,
    val targetFramework: String? = null,
    val referencePaths: List<String>? = null,
) : Message {
    override val type get() = MessageTypes.PROJECT_INFO
}

/** A build of [projectFile] finished: the answer to [RequestBuild], or a build the user started. */
data class ProjectBuilt(val projectFile: String, val succeeded: Boolean, val message: String? = null) : Message {
    override val type get() = MessageTypes.PROJECT_BUILT
}

// ---- Designer -> host -------------------------------------------------------

data object DesignerReady : Message {
    override val type get() = MessageTypes.DESIGNER_READY
}

data object ManifestsRequest : Message {
    override val type get() = MessageTypes.MANIFESTS_REQUEST
}

data class DocumentChanged(val xaml: String?, val revision: Long?) : Message {
    override val type get() = MessageTypes.DOCUMENT_CHANGED
}

data class FocusChanged(val textInputFocused: Boolean) : Message {
    override val type get() = MessageTypes.FOCUS_CHANGED
}

data class ToolboxChanged(val items: List<ToolboxItem>) : Message {
    override val type get() = MessageTypes.TOOLBOX_CHANGED
}

data class SelectionChanged(val selection: SelectionSnapshot) : Message {
    override val type get() = MessageTypes.SELECTION_CHANGED
}

/** [wrapContainers]: the containers Wrap In offers for an item with `canWrap`. */
data class HierarchyChanged(val items: List<HierarchyItem>, val wrapContainers: List<WrapContainer> = emptyList()) : Message {
    override val type get() = MessageTypes.HIERARCHY_CHANGED
}

data class DesignerClosed(val requestId: String?, val xaml: String?) : Message {
    override val type get() = MessageTypes.DESIGNER_CLOSED
}

/** [command]: the `host.command` that failed, if the error is a failed command rather than a document problem. */
data class DesignerError(val message: String, val command: String? = null) : Message {
    override val type get() = MessageTypes.DESIGNER_ERROR
}

/** Show `[start, end)` of the document text: the user selected that element in the designer. */
data class RevealSource(val start: Int, val end: Int) : Message {
    override val type get() = MessageTypes.REVEAL_SOURCE
}

/** The user asked for a build of [projectFile], the project whose build the designer reads. */
data class RequestBuild(val projectFile: String) : Message {
    override val type get() = MessageTypes.REQUEST_BUILD
}

/** The user asked to see a ViewModel type or member in the C# source. */
data class RevealSymbol(val projectFile: String?, val symbol: Symbol) : Message {
    override val type get() = MessageTypes.REVEAL_SYMBOL
}

/** Every binding problem of the document; an empty list clears them. */
data class Diagnostics(val items: List<BindingDiagnostic>) : Message {
    override val type get() = MessageTypes.DIAGNOSTICS
}

/**
 * A key typed into the embedded designer that it did not handle, such as Ctrl+S: keys typed there
 * go to the designer process, never through the IDE's keymap. [virtualKey] is a Windows virtual-key code.
 */
data class UnhandledKey(val virtualKey: Int, val control: Boolean, val shift: Boolean, val alt: Boolean) : Message {
    override val type get() = MessageTypes.UNHANDLED_KEY
}

/** A well-formed message whose `type` this host does not know; callers ignore it. */
data class UnknownMessage(override val type: String) : Message

/** Host command names (PROTOCOL.md, `host.command` names). */
object Commands {
    const val INSERT_CONTROL = "insertControl"
    const val SET_PROPERTY = "setProperty"
    const val SELECT_ELEMENT = "selectElement"
    const val REPARENT_ELEMENT = "reparentElement"
    const val SELECT_AT = "selectAt"
    const val SELECT_ALL = "selectAll"
    const val COPY = "copy"
    const val CUT = "cut"
    const val PASTE = "paste"
    const val DUPLICATE = "duplicate"
    const val UNDO = "undo"
    const val REDO = "redo"
    const val MOVE_UP = "moveUp"
    const val MOVE_DOWN = "moveDown"
    const val DELETE = "delete"
    const val ZOOM_OUT = "zoomOut"
    const val ZOOM_IN = "zoomIn"
    const val ZOOM_FIT = "zoomFit"
    const val ZOOM_RESET = "zoomReset"
    const val TOGGLE_SNAP = "toggleSnap"
    const val TOGGLE_GRID = "toggleGrid"
    const val TOGGLE_RULERS = "toggleRulers"
    const val LOAD_CONTROLS = "loadControls"
    const val RUN_PREVIEW = "runPreview"
    const val WRAP_IN = "wrapIn"
    const val UNWRAP = "unwrap"
    const val INSERT_ROW_ABOVE = "insertRowAbove"
    const val INSERT_ROW_BELOW = "insertRowBelow"
    const val INSERT_COLUMN_BEFORE = "insertColumnBefore"
    const val INSERT_COLUMN_AFTER = "insertColumnAfter"
    const val DELETE_ROW = "deleteRow"
    const val DELETE_COLUMN = "deleteColumn"
    const val SELECT_PARENT = "selectParent"
    const val SELECT_FIRST_CHILD = "selectFirstChild"
    const val SELECT_NEXT_SIBLING = "selectNextSibling"
    const val SELECT_PREVIOUS_SIBLING = "selectPreviousSibling"
    const val BRING_TO_FRONT = "bringToFront"
    const val SEND_TO_BACK = "sendToBack"
}

/**
 * One JSON object per line (PROTOCOL.md section 2). Nulls are omitted on write, like
 * the .NET side (`JsonIgnoreCondition.WhenWritingNull`); unknown properties are ignored on read.
 */
object Protocol {
    private val gson = GsonBuilder().disableHtmlEscaping().create()

    fun encode(message: Message): String {
        val o = JsonObject()
        o.addProperty("type", message.type)
        when (message) {
            is HostReady -> {
                o.addProperty("host", message.host)
                o.putIfNotNull("fileName", message.fileName)
                message.features?.let { features -> o.add("features", JsonArray().apply { features.forEach(::add) }) }
            }
            is DocumentLoad -> {
                o.addProperty("xaml", message.xaml)
                o.putIfNotNull("fileName", message.fileName)
            }
            is DocumentApplied -> o.addProperty("revision", message.revision)
            is ManifestsPush -> message.body.entrySet()
                .filter { it.key != "type" }
                .forEach { (key, value) -> o.add(key, value.deepCopy()) }
            is HostCommand -> {
                o.addProperty("command", message.command)
                o.putIfNotNull("controlType", message.controlType)
                o.putIfNotNull("elementId", message.elementId)
                o.putIfNotNull("propertyName", message.propertyName)
                o.putIfNotNull("value", message.value)
                message.offset?.let { o.addProperty("offset", it) }
            }
            is HostClose -> o.addProperty("requestId", message.requestId)
            is ProjectInfo -> {
                o.addProperty("projectFile", message.projectFile)
                o.putIfNotNull("assemblyPath", message.assemblyPath)
                o.putIfNotNull("targetFramework", message.targetFramework)
                message.referencePaths?.let { paths -> o.add("referencePaths", JsonArray().apply { paths.forEach(::add) }) }
            }
            is ProjectBuilt -> {
                o.addProperty("projectFile", message.projectFile)
                o.addProperty("succeeded", message.succeeded)
                o.putIfNotNull("message", message.message)
            }
            HostActivate, DesignerReady, ManifestsRequest -> Unit
            is DocumentChanged -> {
                o.putIfNotNull("xaml", message.xaml)
                message.revision?.let { o.addProperty("revision", it) }
            }
            is FocusChanged -> o.addProperty("textInputFocused", message.textInputFocused)
            is ToolboxChanged -> o.add("toolboxItems", JsonArray().apply {
                message.items.forEach { add(encodeToolboxItem(it)) }
            })
            is SelectionChanged -> o.add("selection", encodeSelection(message.selection))
            is HierarchyChanged -> {
                o.add("hierarchyItems", JsonArray().apply { message.items.forEach { add(encodeHierarchyItem(it)) } })
                o.add("wrapContainers", encodeWrapContainers(message.wrapContainers))
            }
            is DesignerClosed -> {
                o.putIfNotNull("requestId", message.requestId)
                o.putIfNotNull("xaml", message.xaml)
            }
            is DesignerError -> {
                o.addProperty("message", message.message)
                o.putIfNotNull("command", message.command)
            }
            is RevealSource -> o.add("sourceRange", JsonObject().apply {
                addProperty("start", message.start)
                addProperty("end", message.end)
            })
            is RequestBuild -> o.addProperty("projectFile", message.projectFile)
            is RevealSymbol -> {
                o.putIfNotNull("projectFile", message.projectFile)
                o.add("symbol", encodeSymbol(message.symbol))
            }
            is Diagnostics -> o.add("bindingDiagnostics", JsonArray().apply {
                message.items.forEach { add(encodeBindingDiagnostic(it)) }
            })
            is UnhandledKey -> o.add("keyStroke", JsonObject().apply {
                addProperty("virtualKey", message.virtualKey)
                addProperty("control", message.control)
                addProperty("shift", message.shift)
                addProperty("alt", message.alt)
            })
            is UnknownMessage -> Unit
        }
        return gson.toJson(o)
    }

    /** Returns null for blank or malformed input, so a bad payload never throws into the IDE. */
    fun decode(line: String?): Message? {
        if (line.isNullOrBlank()) return null
        val o = try {
            JsonParser.parseString(line) as? JsonObject
        } catch (_: RuntimeException) {
            null
        } ?: return null
        val type = o.str("type")?.takeIf { it.isNotEmpty() } ?: return null
        return try {
            decodeObject(type, o)
        } catch (_: RuntimeException) {
            null
        }
    }

    fun parseObject(json: String): JsonObject? = try {
        JsonParser.parseString(json) as? JsonObject
    } catch (_: RuntimeException) {
        null
    }

    private fun decodeObject(type: String, o: JsonObject): Message = when (type) {
        MessageTypes.HOST_READY -> HostReady(o.str("host") ?: "", o.str("fileName"), o.strings("features"))
        MessageTypes.DOCUMENT_LOAD -> DocumentLoad(o.str("xaml") ?: "", o.str("fileName"))
        MessageTypes.DOCUMENT_APPLIED -> DocumentApplied(o.long("revision") ?: 0L)
        MessageTypes.MANIFESTS_PUSH -> ManifestsPush(o.deepCopy().apply { remove("type") })
        MessageTypes.HOST_COMMAND -> HostCommand(
            command = o.str("command") ?: "",
            controlType = o.str("controlType"),
            elementId = o.str("elementId"),
            propertyName = o.str("propertyName"),
            value = o.str("value"),
            offset = o.long("offset")?.toInt(),
        )
        MessageTypes.HOST_CLOSE -> HostClose(o.str("requestId") ?: "")
        MessageTypes.HOST_ACTIVATE -> HostActivate
        MessageTypes.PROJECT_INFO -> ProjectInfo(
            projectFile = o.str("projectFile") ?: "",
            assemblyPath = o.str("assemblyPath"),
            targetFramework = o.str("targetFramework"),
            referencePaths = o.strings("referencePaths"),
        )
        MessageTypes.PROJECT_BUILT -> ProjectBuilt(o.str("projectFile") ?: "", o.bool("succeeded"), o.str("message"))
        MessageTypes.DESIGNER_READY -> DesignerReady
        MessageTypes.MANIFESTS_REQUEST -> ManifestsRequest
        MessageTypes.DOCUMENT_CHANGED -> DocumentChanged(o.str("xaml"), o.long("revision"))
        MessageTypes.FOCUS_CHANGED -> FocusChanged(o.bool("textInputFocused"))
        MessageTypes.TOOLBOX_CHANGED -> ToolboxChanged(o.objects("toolboxItems").map(::decodeToolboxItem))
        MessageTypes.SELECTION_CHANGED -> {
            val selection = o.get("selection") as? JsonObject
            if (selection == null) UnknownMessage(type) else SelectionChanged(decodeSelection(selection))
        }
        MessageTypes.HIERARCHY_CHANGED -> HierarchyChanged(
            o.objects("hierarchyItems").map(::decodeHierarchyItem),
            decodeWrapContainers(o),
        )
        MessageTypes.DESIGNER_CLOSED -> DesignerClosed(o.str("requestId"), o.str("xaml"))
        MessageTypes.DESIGNER_ERROR -> DesignerError(o.str("message") ?: "Unknown designer error", o.str("command"))
        MessageTypes.REVEAL_SOURCE -> {
            val range = o.get("sourceRange") as? JsonObject
            if (range == null) UnknownMessage(type) else RevealSource(range.int("start"), range.int("end"))
        }
        MessageTypes.REQUEST_BUILD -> RequestBuild(o.str("projectFile") ?: "")
        MessageTypes.REVEAL_SYMBOL -> {
            val symbol = o.get("symbol") as? JsonObject
            if (symbol == null) UnknownMessage(type) else RevealSymbol(o.str("projectFile"), decodeSymbol(symbol))
        }
        MessageTypes.DIAGNOSTICS -> Diagnostics(o.objects("bindingDiagnostics").map(::decodeBindingDiagnostic))
        MessageTypes.UNHANDLED_KEY -> {
            val key = o.get("keyStroke") as? JsonObject
            if (key == null) {
                UnknownMessage(type)
            } else {
                UnhandledKey(key.int("virtualKey"), key.bool("control"), key.bool("shift"), key.bool("alt"))
            }
        }
        else -> UnknownMessage(type)
    }

    private fun encodeSymbol(s: Symbol) = JsonObject().apply {
        addProperty("typeName", s.typeName)
        putIfNotNull("assemblyName", s.assemblyName)
        putIfNotNull("memberName", s.memberName)
        putIfNotNull("sourceMemberName", s.sourceMemberName)
        putIfNotNull("sourceMemberKind", s.sourceMemberKind)
    }

    private fun decodeSymbol(o: JsonObject) = Symbol(
        typeName = o.str("typeName") ?: "",
        assemblyName = o.str("assemblyName"),
        memberName = o.str("memberName"),
        sourceMemberName = o.str("sourceMemberName"),
        sourceMemberKind = o.str("sourceMemberKind"),
    )

    private fun encodeBindingDiagnostic(d: BindingDiagnostic) = JsonObject().apply {
        addProperty("code", d.code)
        addProperty("severity", d.severity)
        addProperty("message", d.message)
        add("sourceRange", JsonObject().apply {
            addProperty("start", d.start)
            addProperty("end", d.end)
        })
    }

    private fun decodeBindingDiagnostic(o: JsonObject): BindingDiagnostic {
        val range = o.get("sourceRange") as? JsonObject
        return BindingDiagnostic(
            code = o.str("code") ?: "",
            severity = o.str("severity") ?: "",
            message = o.str("message") ?: "",
            start = range?.int("start") ?: 0,
            end = range?.int("end") ?: 0,
        )
    }

    private fun encodeToolboxItem(item: ToolboxItem) = JsonObject().apply {
        addProperty("controlType", item.controlType)
        addProperty("displayName", item.displayName)
        addProperty("category", item.category)
    }

    private fun decodeToolboxItem(o: JsonObject) = ToolboxItem(
        controlType = o.str("controlType") ?: "",
        displayName = o.str("displayName") ?: "",
        category = o.str("category") ?: "",
    )

    private fun encodeSelection(s: SelectionSnapshot) = JsonObject().apply {
        addProperty("selectionCount", s.selectionCount)
        putIfNotNull("elementId", s.elementId)
        addProperty("displayName", s.displayName)
        add("properties", JsonArray().apply { s.properties.forEach { add(encodeProperty(it)) } })
        addProperty("canUndo", s.canUndo)
        addProperty("canRedo", s.canRedo)
        addProperty("canCopy", s.canCopy)
        addProperty("canCut", s.canCut)
        addProperty("canPaste", s.canPaste)
        addProperty("canDuplicate", s.canDuplicate)
        addProperty("canDelete", s.canDelete)
        addProperty("canUnwrap", s.canUnwrap)
        add("wrapContainers", encodeWrapContainers(s.wrapContainers))
        addProperty("canEditGridRows", s.canEditGridRows)
        addProperty("canEditGridColumns", s.canEditGridColumns)
        addProperty("canDeleteGridRow", s.canDeleteGridRow)
        addProperty("canDeleteGridColumn", s.canDeleteGridColumn)
    }

    private fun decodeSelection(o: JsonObject) = SelectionSnapshot(
        selectionCount = o.int("selectionCount"),
        elementId = o.str("elementId"),
        displayName = o.str("displayName") ?: "",
        properties = o.objects("properties").map(::decodeProperty),
        canUndo = o.bool("canUndo"),
        canRedo = o.bool("canRedo"),
        canCopy = o.bool("canCopy"),
        canCut = o.bool("canCut"),
        canPaste = o.bool("canPaste"),
        canDuplicate = o.bool("canDuplicate"),
        canDelete = o.bool("canDelete"),
        canUnwrap = o.bool("canUnwrap"),
        wrapContainers = decodeWrapContainers(o),
        canEditGridRows = o.bool("canEditGridRows"),
        canEditGridColumns = o.bool("canEditGridColumns"),
        canDeleteGridRow = o.bool("canDeleteGridRow"),
        canDeleteGridColumn = o.bool("canDeleteGridColumn"),
    )

    private fun encodeWrapContainers(containers: List<WrapContainer>) = JsonArray().apply {
        containers.forEach { container ->
            add(JsonObject().apply {
                addProperty("controlType", container.controlType)
                addProperty("displayName", container.displayName)
            })
        }
    }

    private fun decodeWrapContainers(o: JsonObject) = o.objects("wrapContainers").map {
        WrapContainer(controlType = it.str("controlType") ?: "", displayName = it.str("displayName") ?: "")
    }

    private fun encodeProperty(p: PropertySnapshot) = JsonObject().apply {
        addProperty("name", p.name)
        putIfNotNull("value", p.value)
        addProperty("valueType", p.valueType)
        addProperty("category", p.category)
        addProperty("isReadOnly", p.isReadOnly)
        p.enumValues?.let { values -> add("enumValues", JsonArray().apply { values.forEach(::add) }) }
        p.isSet?.let { addProperty("isSet", it) }
        putIfNotNull("defaultValue", p.defaultValue)
    }

    private fun decodeProperty(o: JsonObject) = PropertySnapshot(
        name = o.str("name") ?: "",
        value = o.str("value"),
        valueType = o.str("valueType") ?: "System.String",
        category = o.str("category") ?: "",
        isReadOnly = o.bool("isReadOnly"),
        enumValues = o.strings("enumValues"),
        isSet = if (o.has("isSet") && !o.get("isSet").isJsonNull) o.bool("isSet") else null,
        defaultValue = o.str("defaultValue"),
    )

    private fun encodeHierarchyItem(h: HierarchyItem) = JsonObject().apply {
        addProperty("elementId", h.elementId)
        putIfNotNull("parentElementId", h.parentElementId)
        addProperty("displayName", h.displayName)
        putIfNotNull("name", h.name)
        addProperty("depth", h.depth)
        addProperty("childCount", h.childCount)
        addProperty("isSelected", h.isSelected)
        addProperty("canMoveUp", h.canMoveUp)
        addProperty("canMoveDown", h.canMoveDown)
        addProperty("canDelete", h.canDelete)
        addProperty("canWrap", h.canWrap)
        addProperty("canUnwrap", h.canUnwrap)
        addProperty("canEditGridRows", h.canEditGridRows)
        addProperty("canEditGridColumns", h.canEditGridColumns)
        addProperty("canDeleteGridRow", h.canDeleteGridRow)
        addProperty("canDeleteGridColumn", h.canDeleteGridColumn)
    }

    private fun decodeHierarchyItem(o: JsonObject) = HierarchyItem(
        elementId = o.str("elementId") ?: "",
        parentElementId = o.str("parentElementId"),
        displayName = o.str("displayName") ?: "",
        depth = o.int("depth"),
        childCount = o.int("childCount"),
        isSelected = o.bool("isSelected"),
        canMoveUp = o.bool("canMoveUp"),
        canMoveDown = o.bool("canMoveDown"),
        canDelete = o.bool("canDelete"),
        name = o.str("name"),
        canWrap = o.bool("canWrap"),
        canUnwrap = o.bool("canUnwrap"),
        canEditGridRows = o.bool("canEditGridRows"),
        canEditGridColumns = o.bool("canEditGridColumns"),
        canDeleteGridRow = o.bool("canDeleteGridRow"),
        canDeleteGridColumn = o.bool("canDeleteGridColumn"),
    )

    private fun JsonObject.putIfNotNull(key: String, value: String?) {
        if (value != null) addProperty(key, value)
    }

    private fun JsonElement.asStringOrNull(): String? =
        if (isJsonPrimitive) asJsonPrimitive.asString else null

    private fun JsonObject.str(key: String): String? = get(key)?.asStringOrNull()

    private fun JsonObject.long(key: String): Long? {
        val p = get(key)?.takeIf { it.isJsonPrimitive }?.asJsonPrimitive ?: return null
        return if (p.isNumber) p.asLong else p.asString.toLongOrNull()
    }

    private fun JsonObject.int(key: String): Int = long(key)?.toInt() ?: 0

    private fun JsonObject.bool(key: String): Boolean {
        val p = get(key)?.takeIf { it.isJsonPrimitive }?.asJsonPrimitive ?: return false
        return if (p.isBoolean) p.asBoolean else p.asString.equals("true", ignoreCase = true)
    }

    private fun JsonObject.strings(key: String): List<String>? =
        (get(key) as? JsonArray)?.mapNotNull { it.asStringOrNull() }

    private fun JsonObject.objects(key: String): List<JsonObject> =
        (get(key) as? JsonArray)?.filterIsInstance<JsonObject>() ?: emptyList()
}
