using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

using MauiDesigner.Host.Manifests;

namespace MauiDesigner.Host.Protocol
{
    /// <summary>
    /// The message contract between an IDE host and a designer process.
    /// </summary>
    public static class MessageTypes
    {
        // Host -> designer
        public const string HostReady = "host.ready";
        public const string DocumentLoad = "document.load";
        public const string ManifestsPush = "manifests.push";
        public const string HostClose = "host.close";
        public const string HostCommand = "host.command";
        public const string DocumentApplied = "document.applied";
        public const string HostActivate = "host.activate";
        public const string ProjectInfo = "project.info";

        // Designer -> host
        public const string DesignerReady = "designer.ready";
        public const string DocumentChanged = "document.changed";
        public const string ManifestsRequest = "manifests.request";
        public const string DesignerError = "designer.error";
        public const string DesignerClosed = "designer.closed";
        public const string DesignerFocusChanged = "designer.focusChanged";
        public const string DesignerToolboxChanged = "designer.toolboxChanged";
        public const string DesignerSelectionChanged = "designer.selectionChanged";
        public const string DesignerHierarchyChanged = "designer.hierarchyChanged";
        public const string DesignerRevealSource = "designer.revealSource";
    }

    /// <summary>The <c>host.command</c> names a designer understands (docs/PROTOCOL.md section 3).</summary>
    public static class HostCommands
    {
        /// <summary>Selects the innermost element at <c>offset</c> in the document text.</summary>
        public const string SelectAt = "selectAt";

        /// <summary>Wraps the selection in the container named by <c>controlType</c>.</summary>
        public const string WrapIn = "wrapIn";

        /// <summary>Replaces the selected container with its children.</summary>
        public const string Unwrap = "unwrap";

        // Rows and columns of the Grid that contains the selected element, relative to the
        // row or column the element starts in.
        public const string InsertRowAbove = "insertRowAbove";
        public const string InsertRowBelow = "insertRowBelow";
        public const string InsertColumnBefore = "insertColumnBefore";
        public const string InsertColumnAfter = "insertColumnAfter";
        public const string DeleteRow = "deleteRow";
        public const string DeleteColumn = "deleteColumn";

        // Selection navigation, relative to the selected element (Scene Builder's Select
        // Parent, Select Next and Select Previous, plus the first child).
        public const string SelectParent = "selectParent";
        public const string SelectFirstChild = "selectFirstChild";
        public const string SelectNextSibling = "selectNextSibling";
        public const string SelectPreviousSibling = "selectPreviousSibling";

        // Drawing order: the selected element becomes the last (front) or first (back) child
        // of its parent. Bring Forward and Send Backward are moveDown and moveUp.
        public const string BringToFront = "bringToFront";
        public const string SendToBack = "sendToBack";
    }

    /// <summary>A single message in either direction.</summary>
    public sealed class DesignerMessage
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("host")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Host { get; set; }

        [JsonPropertyName("fileName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FileName { get; set; }

        [JsonPropertyName("xaml")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Xaml { get; set; }

        [JsonPropertyName("message")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Message { get; set; }

        [JsonPropertyName("requestId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RequestId { get; set; }

        [JsonPropertyName("revision")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? Revision { get; set; }

        /// <summary>
        /// The <c>host.command</c> name. In <c>designer.error</c>, the command that failed,
        /// so the host can show it as a notification rather than as a document problem.
        /// </summary>
        [JsonPropertyName("command")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Command { get; set; }

        [JsonPropertyName("textInputFocused")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? TextInputFocused { get; set; }

        [JsonPropertyName("manifests")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<CustomControlManifest>? Manifests { get; set; }

        [JsonPropertyName("target")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Target { get; set; }

        [JsonPropertyName("assemblies")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<RuntimeAssemblyDefinition>? Assemblies { get; set; }

        [JsonPropertyName("packages")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<RuntimePackageDefinition>? Packages { get; set; }

        [JsonPropertyName("nativeLibraries")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<NativeLibraryDefinition>? NativeLibraries { get; set; }

        [JsonPropertyName("startupMethods")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<PackageStartupMethod>? StartupMethods { get; set; }

        [JsonPropertyName("diagnostics")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ManifestDiagnostic>? Diagnostics { get; set; }

        [JsonPropertyName("toolboxItems")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<DesignerToolboxItem>? ToolboxItems { get; set; }

        [JsonPropertyName("selection")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DesignerSelectionSnapshot? Selection { get; set; }

        [JsonPropertyName("hierarchyItems")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<DesignerHierarchyItem>? HierarchyItems { get; set; }

        /// <summary>
        /// In <c>designer.hierarchyChanged</c>: the containers <c>wrapIn</c> accepts for a
        /// single element, offered for every item with <see cref="DesignerHierarchyItem.CanWrap"/>.
        /// </summary>
        [JsonPropertyName("wrapContainers")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<DesignerWrapContainer>? WrapContainers { get; set; }

        [JsonPropertyName("controlType")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ControlType { get; set; }

        [JsonPropertyName("elementId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ElementId { get; set; }

        [JsonPropertyName("propertyName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PropertyName { get; set; }

        [JsonPropertyName("value")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Value { get; set; }

        [JsonPropertyName("offset")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Offset { get; set; }

        [JsonPropertyName("sourceRange")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DesignerSourceRange? SourceRange { get; set; }

        /// <summary>In <c>project.info</c>: the project file (<c>.csproj</c>) the document belongs to.</summary>
        [JsonPropertyName("projectFile")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ProjectFile { get; set; }

        /// <summary>In <c>project.info</c>: the project's compiled assembly, if the host knows it.</summary>
        [JsonPropertyName("assemblyPath")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AssemblyPath { get; set; }

        /// <summary>In <c>project.info</c>: the target framework <see cref="AssemblyPath"/> was built for.</summary>
        [JsonPropertyName("targetFramework")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TargetFramework { get; set; }

        /// <summary>In <c>project.info</c>: reference assemblies, or folders of them, the build used.</summary>
        [JsonPropertyName("referencePaths")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? ReferencePaths { get; set; }
    }

    /// <summary>
    /// Where the project of the open document is built (<c>project.info</c>), so the designer
    /// can read its ViewModels. Everything but <see cref="ProjectFile"/> is optional: the
    /// designer finds the assembly under the project's <c>obj/</c> folder itself.
    /// </summary>
    public sealed class DesignerProjectInfo
    {
        public string ProjectFile { get; set; } = string.Empty;

        public string? AssemblyPath { get; set; }

        public string? TargetFramework { get; set; }

        public List<string>? ReferencePaths { get; set; }
    }

    /// <summary>
    /// An element's extent <c>[start, end)</c> in the document text, in UTF-16 code units —
    /// the same offsets as the text the host sent in <c>document.load</c> or received in
    /// <c>document.changed</c>.
    /// </summary>
    public sealed class DesignerSourceRange
    {
        [JsonPropertyName("start")]
        public int Start { get; set; }

        [JsonPropertyName("end")]
        public int End { get; set; }
    }

    /// <summary>Builds and parses <see cref="DesignerMessage"/> payloads.</summary>
    public static class DesignerProtocol
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static string HostReady(string host, string? fileName = null) =>
            Serialize(new DesignerMessage { Type = MessageTypes.HostReady, Host = host, FileName = fileName });

        public static string DocumentLoad(string xaml, string? fileName = null) =>
            Serialize(new DesignerMessage { Type = MessageTypes.DocumentLoad, Xaml = xaml, FileName = fileName });

        public static string ManifestsPush(ProjectControlManifest projectControls) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.ManifestsPush,
                Target = projectControls.Target,
                Manifests = projectControls.Manifests,
                Assemblies = projectControls.Assemblies,
                Packages = projectControls.Packages,
                NativeLibraries = projectControls.NativeLibraries,
                StartupMethods = projectControls.StartupMethods,
                Diagnostics = projectControls.Diagnostics
            });

        public static string ProjectInfo(DesignerProjectInfo project) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.ProjectInfo,
                ProjectFile = project.ProjectFile,
                AssemblyPath = project.AssemblyPath,
                TargetFramework = project.TargetFramework,
                ReferencePaths = project.ReferencePaths
            });

        public static string HostClose(string requestId) =>
            Serialize(new DesignerMessage { Type = MessageTypes.HostClose, RequestId = requestId });

        public static string HostCommand(string command) =>
            Serialize(new DesignerMessage { Type = MessageTypes.HostCommand, Command = command });

        public static string HostInsertControl(string controlType) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.HostCommand,
                Command = "insertControl",
                ControlType = controlType
            });

        public static string HostWrapIn(string controlType) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.HostCommand,
                Command = HostCommands.WrapIn,
                ControlType = controlType
            });

        public static string HostSetProperty(
            string elementId,
            string propertyName,
            string? value) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.HostCommand,
                Command = "setProperty",
                ElementId = elementId,
                PropertyName = propertyName,
                Value = value
            });

        public static string HostHierarchyCommand(
            string command,
            string elementId,
            string? targetElementId = null) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.HostCommand,
                Command = command,
                ElementId = elementId,
                Value = targetElementId
            });

        public static string HostSelectAt(int offset) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.HostCommand,
                Command = HostCommands.SelectAt,
                Offset = offset
            });

        public static string DocumentApplied(long revision) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.DocumentApplied,
                Revision = revision
            });

        public static string DesignerFocusChanged(bool textInputFocused) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerFocusChanged,
                TextInputFocused = textInputFocused
            });

        public static bool IsCloseResponseFor(DesignerMessage? message, string requestId) =>
            message?.Type == MessageTypes.DesignerClosed &&
            message.RequestId == requestId;

        public static string Serialize(DesignerMessage message) => JsonSerializer.Serialize(message, Options);

        /// <summary>
        /// Parses a message posted by the designer. Returns <c>null</c> instead of
        /// throwing so a malformed payload can never take down the IDE.
        /// </summary>
        public static DesignerMessage? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                var message = JsonSerializer.Deserialize<DesignerMessage>(json!, Options);
                return string.IsNullOrEmpty(message?.Type) ? null : message;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public sealed class DesignerToolboxItem
    {
        [JsonPropertyName("controlType")]
        public string ControlType { get; set; } = string.Empty;

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string Category { get; set; } = string.Empty;
    }

    public sealed class DesignerSelectionSnapshot
    {
        [JsonPropertyName("selectionCount")]
        public int SelectionCount { get; set; }

        [JsonPropertyName("elementId")]
        public string? ElementId { get; set; }

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("properties")]
        public List<DesignerPropertySnapshot> Properties { get; set; } =
            new List<DesignerPropertySnapshot>();

        [JsonPropertyName("canUndo")]
        public bool CanUndo { get; set; }

        [JsonPropertyName("canRedo")]
        public bool CanRedo { get; set; }

        [JsonPropertyName("canCopy")]
        public bool CanCopy { get; set; }

        [JsonPropertyName("canCut")]
        public bool CanCut { get; set; }

        [JsonPropertyName("canPaste")]
        public bool CanPaste { get; set; }

        [JsonPropertyName("canDuplicate")]
        public bool CanDuplicate { get; set; }

        [JsonPropertyName("canDelete")]
        public bool CanDelete { get; set; }

        // Structure commands. Designers before these fields existed do not send them, so
        // hosts read a missing field as false or empty.

        [JsonPropertyName("canUnwrap")]
        public bool CanUnwrap { get; set; }

        /// <summary>The containers <c>wrapIn</c> accepts for the selection, in menu order.</summary>
        [JsonPropertyName("wrapContainers")]
        public List<DesignerWrapContainer> WrapContainers { get; set; } =
            new List<DesignerWrapContainer>();

        /// <summary>Whether <c>insertRowAbove</c>/<c>insertRowBelow</c> apply: the selected element is in a Grid.</summary>
        [JsonPropertyName("canEditGridRows")]
        public bool CanEditGridRows { get; set; }

        [JsonPropertyName("canEditGridColumns")]
        public bool CanEditGridColumns { get; set; }

        /// <summary>Whether <c>deleteRow</c> applies: the Grid has more than one row.</summary>
        [JsonPropertyName("canDeleteGridRow")]
        public bool CanDeleteGridRow { get; set; }

        [JsonPropertyName("canDeleteGridColumn")]
        public bool CanDeleteGridColumn { get; set; }
    }

    public sealed class DesignerWrapContainer
    {
        [JsonPropertyName("controlType")]
        public string ControlType { get; set; } = string.Empty;

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;
    }

    public sealed class DesignerHierarchyItem
    {
        [JsonPropertyName("elementId")]
        public string ElementId { get; set; } = string.Empty;

        [JsonPropertyName("parentElementId")]
        public string? ParentElementId { get; set; }

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>The element's <c>x:Name</c>, if it has one.</summary>
        [JsonPropertyName("name")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }

        [JsonPropertyName("depth")]
        public int Depth { get; set; }

        [JsonPropertyName("childCount")]
        public int ChildCount { get; set; }

        [JsonPropertyName("isSelected")]
        public bool IsSelected { get; set; }

        [JsonPropertyName("canMoveUp")]
        public bool CanMoveUp { get; set; }

        [JsonPropertyName("canMoveDown")]
        public bool CanMoveDown { get; set; }

        [JsonPropertyName("canDelete")]
        public bool CanDelete { get; set; }

        // The structure commands as they apply when this element alone is selected, so a
        // host can build a row's context menu before the selection snapshot for it arrives.
        // Designers before these fields existed do not send them; hosts read them as false.

        /// <summary>Whether <c>wrapIn</c> accepts the element, with any container of the message's <c>wrapContainers</c>.</summary>
        [JsonPropertyName("canWrap")]
        public bool CanWrap { get; set; }

        [JsonPropertyName("canUnwrap")]
        public bool CanUnwrap { get; set; }

        [JsonPropertyName("canEditGridRows")]
        public bool CanEditGridRows { get; set; }

        [JsonPropertyName("canEditGridColumns")]
        public bool CanEditGridColumns { get; set; }

        [JsonPropertyName("canDeleteGridRow")]
        public bool CanDeleteGridRow { get; set; }

        [JsonPropertyName("canDeleteGridColumn")]
        public bool CanDeleteGridColumn { get; set; }
    }

    public sealed class DesignerPropertySnapshot
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("value")]
        public string? Value { get; set; }

        /// <summary>
        /// Whether the XAML sets the property. Null from designers that predate the field:
        /// read it as <c>Value != null</c> (<see cref="IsSetOrLegacy"/>).
        /// </summary>
        [JsonPropertyName("isSet")]
        public bool? IsSet { get; set; }

        /// <summary>The value the property has when the XAML does not set it, if known.</summary>
        [JsonPropertyName("defaultValue")]
        public string? DefaultValue { get; set; }

        [JsonIgnore]
        public bool IsSetOrLegacy => IsSet ?? Value != null;

        [JsonPropertyName("valueType")]
        public string ValueType { get; set; } = typeof(string).FullName;

        [JsonPropertyName("category")]
        public string Category { get; set; } = string.Empty;

        [JsonPropertyName("isReadOnly")]
        public bool IsReadOnly { get; set; }

        [JsonPropertyName("enumValues")]
        public List<string>? EnumValues { get; set; }
    }
}
