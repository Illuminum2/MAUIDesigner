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
        public const string ProjectBuilt = "project.built";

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
        public const string DesignerRequestBuild = "designer.requestBuild";
        public const string DesignerRevealSymbol = "designer.revealSymbol";
        public const string DesignerDiagnostics = "designer.diagnostics";
        public const string DesignerUnhandledKey = "designer.unhandledKey";
    }

    /// <summary>
    /// The optional designer requests a host handles, listed in <c>host.ready</c>'s
    /// <c>features</c> (docs/PROTOCOL.md section 8). The designer offers what they do only
    /// to hosts that list them, and sends <c>designer.diagnostics</c> only to those that ask.
    /// </summary>
    public static class HostFeatures
    {
        /// <summary>The host builds the project on <c>designer.requestBuild</c> and answers <c>project.built</c>.</summary>
        public const string RequestBuild = "requestBuild";

        /// <summary>The host navigates to ViewModel symbols on <c>designer.revealSymbol</c>.</summary>
        public const string RevealSymbol = "revealSymbol";

        /// <summary>The host wants the document's binding problems as <c>designer.diagnostics</c>.</summary>
        public const string Diagnostics = "diagnostics";

        /// <summary>The host runs its own command for the keys the designer leaves (<c>designer.unhandledKey</c>).</summary>
        public const string UnhandledKeys = "unhandledKeys";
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

        [JsonPropertyName("bundledPackages")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<RuntimePackageDefinition>? BundledPackages { get; set; }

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

        /// <summary>In <c>host.ready</c>: the <see cref="HostFeatures"/> the host supports.</summary>
        [JsonPropertyName("features")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? Features { get; set; }

        /// <summary>In <c>project.built</c>: whether the build succeeded.</summary>
        [JsonPropertyName("succeeded")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Succeeded { get; set; }

        /// <summary>In <c>designer.revealSymbol</c>: the ViewModel type or member to show.</summary>
        [JsonPropertyName("symbol")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DesignerSymbol? Symbol { get; set; }

        /// <summary>In <c>designer.diagnostics</c>: every binding problem of the document; empty clears them.</summary>
        [JsonPropertyName("bindingDiagnostics")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<DesignerBindingDiagnostic>? BindingDiagnostics { get; set; }

        /// <summary>In <c>designer.unhandledKey</c>: the key the designer left to the host.</summary>
        [JsonPropertyName("keyStroke")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DesignerKeyStroke? KeyStroke { get; set; }
    }

    /// <summary>
    /// A key pressed in the designer while it is embedded in a Windows IDE tab. Keys typed
    /// there go to the designer process and never through the IDE's key bindings, so the
    /// designer hands the IDE's keys back (<c>designer.unhandledKey</c>).
    /// </summary>
    public sealed class DesignerKeyStroke
    {
        /// <summary>The Windows virtual-key code, such as 0x53 for S or 0x74 for F5.</summary>
        [JsonPropertyName("virtualKey")]
        public int VirtualKey { get; set; }

        [JsonPropertyName("control")]
        public bool Control { get; set; }

        [JsonPropertyName("shift")]
        public bool Shift { get; set; }

        [JsonPropertyName("alt")]
        public bool Alt { get; set; }

        /// <summary>
        /// Whether the IDE gets this key when the designer does not handle it: a chord with Ctrl
        /// or Alt (Ctrl+S, Ctrl+Shift+B) or a function key (F5). Plain keys, which the canvas
        /// uses or which type text, and modifier keys alone stay with the designer; so does
        /// Alt+F4, which Windows itself turns into closing the IDE.
        /// </summary>
        [JsonIgnore]
        public bool BelongsToIde
        {
            get
            {
                const int F1 = 0x70, F4 = 0x73, F24 = 0x87;
                if (IsModifierKey(VirtualKey) || (Alt && VirtualKey == F4))
                {
                    return false;
                }

                return Control || Alt || (VirtualKey >= F1 && VirtualKey <= F24);
            }
        }

        // Shift, Ctrl and Alt, their left and right keys, and the Windows keys.
        private static bool IsModifierKey(int virtualKey) =>
            (virtualKey >= 0x10 && virtualKey <= 0x12) ||
            (virtualKey >= 0xA0 && virtualKey <= 0xA5) ||
            virtualKey == 0x5B || virtualKey == 0x5C;
    }

    /// <summary>
    /// A ViewModel type or member to show in the source (<c>designer.revealSymbol</c>). A host
    /// navigates to the first of <see cref="SourceMemberName"/>, <see cref="MemberName"/> and the
    /// type itself that it finds.
    /// </summary>
    public sealed class DesignerSymbol
    {
        /// <summary>
        /// The metadata name of the type that declares the member: <c>Namespace.Outer+Inner</c>,
        /// a generic type with its arity (<c>Namespace.Box`1</c>).
        /// </summary>
        [JsonPropertyName("typeName")]
        public string TypeName { get; set; } = string.Empty;

        /// <summary>The simple name of the assembly that declares the type.</summary>
        [JsonPropertyName("assemblyName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? AssemblyName { get; set; }

        /// <summary>The member as bindings name it, such as <c>SaveCommand</c>; none for the type itself.</summary>
        [JsonPropertyName("memberName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? MemberName { get; set; }

        /// <summary>
        /// For a member a source generator wrote (CommunityToolkit.Mvvm), the declaration it is
        /// generated from: the <c>[ObservableProperty]</c> field or property, or the
        /// <c>[RelayCommand]</c> method.
        /// </summary>
        [JsonPropertyName("sourceMemberName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SourceMemberName { get; set; }

        /// <summary>A <see cref="SymbolKinds"/> value: <c>field</c>, <c>property</c> or <c>method</c>.</summary>
        [JsonPropertyName("sourceMemberKind")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? SourceMemberKind { get; set; }
    }

    /// <summary>The values of <see cref="DesignerSymbol.SourceMemberKind"/>.</summary>
    public static class SymbolKinds
    {
        public const string Field = "field";
        public const string Property = "property";
        public const string Method = "method";
    }

    /// <summary>How a host finds a <see cref="DesignerSymbol"/> in C# source.</summary>
    public static class DesignerSymbols
    {
        /// <summary>
        /// The type's name as C# source writes it: <c>Namespace.Outer.Inner</c> for
        /// <c>Namespace.Outer+Inner</c>, without the generic arity (<c>Namespace.Box</c> for <c>Namespace.Box`1</c>).
        /// </summary>
        public static string SourceTypeName(string typeName)
        {
            if (typeName is null)
            {
                throw new ArgumentNullException(nameof(typeName));
            }

            var parts = typeName.Split('+');
            for (int index = 0; index < parts.Length; index++)
            {
                int tick = parts[index].IndexOf('`');
                if (tick >= 0)
                {
                    parts[index] = parts[index].Substring(0, tick);
                }
            }

            return string.Join(".", parts);
        }

        /// <summary>The member names to look for, in order: the source member, then the member itself.</summary>
        public static IReadOnlyList<string> MemberCandidates(DesignerSymbol symbol)
        {
            if (symbol is null)
            {
                throw new ArgumentNullException(nameof(symbol));
            }

            var names = new List<string>();
            foreach (string? name in new[] { symbol.SourceMemberName, symbol.MemberName })
            {
                if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name!))
                {
                    names.Add(name!);
                }
            }

            return names;
        }
    }

    /// <summary>A binding problem of the document (<c>designer.diagnostics</c>).</summary>
    public sealed class DesignerBindingDiagnostic
    {
        /// <summary>The designer's code, such as <c>UnknownMember</c> or <c>TypeMismatch</c> (docs/mvvm.md section 7).</summary>
        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        /// <summary><c>error</c>, <c>warning</c> or <c>info</c>.</summary>
        [JsonPropertyName("severity")]
        public string Severity { get; set; } = string.Empty;

        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;

        /// <summary>The text to mark, in the offsets of <c>designer.revealSource</c>.</summary>
        [JsonPropertyName("sourceRange")]
        public DesignerSourceRange SourceRange { get; set; } = new DesignerSourceRange();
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

        public static string HostReady(string host, string? fileName = null, IReadOnlyList<string>? features = null) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.HostReady,
                Host = host,
                FileName = fileName,
                Features = features is null ? null : new List<string>(features)
            });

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
                BundledPackages = projectControls.BundledPackages,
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

        public static string ProjectBuilt(string projectFile, bool succeeded, string? message = null) =>
            Serialize(new DesignerMessage
            {
                Type = MessageTypes.ProjectBuilt,
                ProjectFile = projectFile,
                Succeeded = succeeded,
                Message = message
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
