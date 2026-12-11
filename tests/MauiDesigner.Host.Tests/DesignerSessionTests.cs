using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using MauiDesigner.Host.Manifests;
using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    /// <summary>
    /// The session is the host half of docs/PROTOCOL.md.
    /// </summary>
    public class DesignerSessionTests
    {
        private readonly List<string> _posted = new List<string>();

        private DesignerSession CreateSession() => new DesignerSession(_posted.Add, "visual-studio");

        private IEnumerable<DesignerMessage> Posted() =>
            _posted.Select(DesignerProtocol.Parse).Where(message => message is not null)!;

        private static string FromDesigner(
            string type,
            string? xaml = null,
            string? message = null,
            long? revision = null) =>
            DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = type,
                Xaml = xaml,
                Message = message,
                Revision = revision
            });

        [Fact]
        public void Caret_offsets_go_out_only_once_the_designer_is_ready()
        {
            var session = CreateSession();

            session.SelectAt(5);
            Assert.Empty(_posted);

            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            _posted.Clear();
            session.SelectAt(42);

            DesignerMessage command = Assert.Single(Posted());
            Assert.Equal(MessageTypes.HostCommand, command.Type);
            Assert.Equal(HostCommands.SelectAt, command.Command);
            Assert.Equal(42, command.Offset);
        }

        [Fact]
        public void Reveal_requests_are_raised_with_their_range()
        {
            var session = CreateSession();
            DesignerSourceRange? revealed = null;
            session.SourceRevealRequested += (_, range) => revealed = range;

            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerRevealSource,
                SourceRange = new DesignerSourceRange { Start = 10, End = 30 }
            }));
            session.HandleMessage(FromDesigner(MessageTypes.DesignerRevealSource));

            Assert.NotNull(revealed);
            Assert.Equal(10, revealed!.Start);
            Assert.Equal(30, revealed.End);
        }

        [Fact]
        public void Keys_the_designer_left_are_raised_for_the_ide()
        {
            var session = CreateSession();
            var keys = new List<DesignerKeyStroke>();
            session.UnhandledKey += (_, key) => keys.Add(key);

            session.HandleMessage("""{"type":"designer.unhandledKey","keyStroke":{"virtualKey":83,"control":true,"shift":true,"alt":false}}""");
            session.HandleMessage(FromDesigner(MessageTypes.DesignerUnhandledKey));

            DesignerKeyStroke key = Assert.Single(keys);
            Assert.Equal((0x53, true, true, false), (key.VirtualKey, key.Control, key.Shift, key.Alt));
        }

        [Fact]
        public void Opening_a_document_before_the_designer_is_ready_replays_it()
        {
            var session = CreateSession();

            session.OpenDocument("<ContentPage />", "MainPage.xaml");
            Assert.Empty(_posted);

            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));

            var types = Posted().Select(message => message.Type).ToList();
            Assert.Equal(new[] { MessageTypes.HostReady, MessageTypes.DocumentLoad }, types);

            var load = Posted().Last();
            Assert.Equal("<ContentPage />", load.Xaml);
            Assert.Equal("MainPage.xaml", load.FileName);
        }

        [Fact]
        public void Opening_a_document_after_the_designer_is_ready_sends_it_immediately()
        {
            var session = CreateSession();
            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            _posted.Clear();

            session.OpenDocument("<Grid />", "Other.xaml");

            var load = Assert.Single(Posted());
            Assert.Equal(MessageTypes.DocumentLoad, load.Type);
            Assert.Equal("<Grid />", load.Xaml);
        }

        [Fact]
        public void The_host_announces_which_ide_it_is()
        {
            var session = new DesignerSession(_posted.Add, "rider");

            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));

            Assert.Equal("rider", Posted().First().Host);
        }

        [Fact]
        public void Pending_host_edits_take_precedence_over_close_response()
        {
            Assert.False(DesignerSession.ShouldApplyFinalXaml(true, "<ContentPage />"));
            Assert.True(DesignerSession.ShouldApplyFinalXaml(false, "<ContentPage />"));
            Assert.False(DesignerSession.ShouldApplyFinalXaml(false, null));
        }

        [Fact]
        public void Close_requests_include_their_correlation_id()
        {
            DesignerMessage message = DesignerProtocol.Parse(
                DesignerProtocol.HostClose("close-3"))!;

            Assert.Equal(MessageTypes.HostClose, message.Type);
            Assert.Equal("close-3", message.RequestId);
        }

        [Fact]
        public void Host_commands_include_their_designer_command()
        {
            DesignerMessage message = DesignerProtocol.Parse(
                DesignerProtocol.HostCommand("duplicate"))!;

            Assert.Equal(MessageTypes.HostCommand, message.Type);
            Assert.Equal("duplicate", message.Command);
        }

        [Fact]
        public void Host_commands_carry_toolbox_and_property_arguments()
        {
            DesignerMessage insert = DesignerProtocol.Parse(
                DesignerProtocol.HostInsertControl("Microsoft.Maui.Controls.Button"))!;
            DesignerMessage property = DesignerProtocol.Parse(
                DesignerProtocol.HostSetProperty("button-1", "Text", "Save"))!;

            Assert.Equal("insertControl", insert.Command);
            Assert.Equal("Microsoft.Maui.Controls.Button", insert.ControlType);
            Assert.Equal("setProperty", property.Command);
            Assert.Equal("button-1", property.ElementId);
            Assert.Equal("Text", property.PropertyName);
            Assert.Equal("Save", property.Value);
        }

        [Fact]
        public void Wrap_in_names_the_container_in_control_type()
        {
            DesignerMessage message = DesignerProtocol.Parse(
                DesignerProtocol.HostWrapIn("Microsoft.Maui.Controls.Grid"))!;

            Assert.Equal(HostCommands.WrapIn, message.Command);
            Assert.Equal("Microsoft.Maui.Controls.Grid", message.ControlType);
        }

        [Fact]
        public void Selection_snapshots_of_older_designers_offer_no_structure_commands()
        {
            DesignerMessage message = DesignerProtocol.Parse(
                "{\"type\":\"designer.selectionChanged\",\"selection\":{\"selectionCount\":1,\"elementId\":\"e3\"," +
                "\"displayName\":\"Button\",\"properties\":[],\"canDelete\":true}}")!;

            DesignerSelectionSnapshot selection = message.Selection!;
            Assert.True(selection.CanDelete);
            Assert.False(selection.CanUnwrap);
            Assert.Empty(selection.WrapContainers);
            Assert.False(selection.CanEditGridRows || selection.CanEditGridColumns);
            Assert.False(selection.CanDeleteGridRow || selection.CanDeleteGridColumn);
        }

        [Fact]
        public void Designer_shell_snapshots_are_forwarded_to_the_host()
        {
            var session = CreateSession();
            IReadOnlyList<DesignerToolboxItem>? toolbox = null;
            DesignerSelectionSnapshot? selection = null;
            IReadOnlyList<DesignerHierarchyItem>? hierarchy = null;
            session.ToolboxChanged += (_, items) => toolbox = items;
            session.SelectionChanged += (_, value) => selection = value;
            session.HierarchyChanged += (_, items) => hierarchy = items;

            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerToolboxChanged,
                ToolboxItems = new List<DesignerToolboxItem>
                {
                    new DesignerToolboxItem
                    {
                        ControlType = "Microsoft.Maui.Controls.Button",
                        DisplayName = "Button",
                        Category = "Controls"
                    }
                }
            }));
            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerHierarchyChanged,
                HierarchyItems = new List<DesignerHierarchyItem>
                {
                    new DesignerHierarchyItem
                    {
                        ElementId = "button-1",
                        ParentElementId = "layout-1",
                        DisplayName = "Button",
                        Depth = 2,
                        IsSelected = true
                    }
                }
            }));
            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerSelectionChanged,
                Selection = new DesignerSelectionSnapshot
                {
                    SelectionCount = 1,
                    ElementId = "button-1",
                    DisplayName = "Button",
                    Properties =
                    {
                        new DesignerPropertySnapshot
                        {
                            Name = "Text",
                            Value = "Save",
                            ValueType = typeof(string).FullName!,
                            Category = "Common",
                            EnumValues = new List<string> { "One", "Two" }
                        }
                    }
                }
            }));

            DesignerToolboxItem item = Assert.Single(toolbox!);
            Assert.Equal("Button", item.DisplayName);
            Assert.Equal("button-1", selection!.ElementId);
            Assert.Equal("Save", Assert.Single(selection.Properties).Value);
            Assert.Equal(
                new[] { "One", "Two" },
                Assert.Single(selection.Properties).EnumValues);
            DesignerHierarchyItem hierarchyItem = Assert.Single(hierarchy!);
            Assert.Equal("layout-1", hierarchyItem.ParentElementId);
            Assert.True(hierarchyItem.IsSelected);
        }

        [Fact]
        public void Hierarchy_commands_carry_source_and_destination_ids()
        {
            string json = DesignerProtocol.HostHierarchyCommand(
                "reparentElement",
                "button-1",
                "grid-1");

            DesignerMessage message = JsonSerializer.Deserialize<DesignerMessage>(json)!;

            Assert.Equal("reparentElement", message.Command);
            Assert.Equal("button-1", message.ElementId);
            Assert.Equal("grid-1", message.Value);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Designer_focus_messages_identify_text_input_focus(bool focused)
        {
            DesignerMessage message = DesignerProtocol.Parse(
                DesignerProtocol.DesignerFocusChanged(focused))!;

            Assert.Equal(MessageTypes.DesignerFocusChanged, message.Type);
            Assert.Equal(focused, message.TextInputFocused);
        }

        [Fact]
        public void Close_responses_only_match_their_own_request()
        {
            var response = new DesignerMessage
            {
                Type = MessageTypes.DesignerClosed,
                RequestId = "close-4",
                Xaml = "<ContentPage />"
            };

            Assert.True(DesignerProtocol.IsCloseResponseFor(response, "close-4"));
            Assert.False(DesignerProtocol.IsCloseResponseFor(response, "close-old"));
        }

        [Fact]
        public void Designer_edits_are_rejected_during_close_or_pending_host_updates()
        {
            Assert.True(DesignerSession.ShouldAcceptDesignerEdit(false, false, 3, 3));
            Assert.False(DesignerSession.ShouldAcceptDesignerEdit(true, false, 3, 3));
            Assert.False(DesignerSession.ShouldAcceptDesignerEdit(false, true, 3, 3));
            Assert.False(DesignerSession.ShouldAcceptDesignerEdit(false, false, 2, 3));
        }

        [Fact]
        public void Accepted_designer_edits_become_the_current_xaml()
        {
            var session = CreateSession();
            session.OpenDocument("<ContentPage />", "MainPage.xaml");

            var changes = new List<string>();
            session.DocumentChanged += (_, args) => changes.Add(args.Xaml);

            session.HandleMessage(FromDesigner(MessageTypes.DocumentChanged, "<ContentPage><Label /></ContentPage>"));

            Assert.Single(changes);
            session.AcceptDesignerEdit(new DesignerDocumentChangedEventArgs(changes[0]));
            Assert.Equal("<ContentPage><Label /></ContentPage>", session.CurrentXaml);
        }

        [Fact]
        public void Designer_edit_is_acknowledged_only_after_the_host_accepts_it()
        {
            var session = CreateSession();
            session.OpenDocument("<Grid />", "MainPage.xaml");
            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            _posted.Clear();
            DesignerDocumentChangedEventArgs? edit = null;
            session.DocumentChanged += (_, args) => edit = args;

            session.HandleMessage(
                FromDesigner(
                    MessageTypes.DocumentChanged,
                    "<Grid><Label /></Grid>",
                    revision: 42));

            Assert.NotNull(edit);
            Assert.Equal("<Grid />", session.CurrentXaml);
            Assert.Empty(_posted);

            session.AcceptDesignerEdit(edit!);

            Assert.Equal("<Grid><Label /></Grid>", session.CurrentXaml);
            DesignerMessage acknowledgment = Assert.Single(Posted());
            Assert.Equal(MessageTypes.DocumentApplied, acknowledgment.Type);
            Assert.Equal(42, acknowledgment.Revision);
        }

        [Fact]
        public void Retried_current_designer_edit_is_acknowledged_without_reapplying()
        {
            var session = CreateSession();
            session.OpenDocument("<Grid />", "MainPage.xaml");
            _posted.Clear();
            int changes = 0;
            session.DocumentChanged += (_, _) => changes++;

            session.HandleMessage(
                FromDesigner(MessageTypes.DocumentChanged, "<Grid />", revision: 7));

            Assert.Equal(0, changes);
            DesignerMessage acknowledgment = Assert.Single(Posted());
            Assert.Equal(MessageTypes.DocumentApplied, acknowledgment.Type);
            Assert.Equal(7, acknowledgment.Revision);
        }

        [Fact]
        public void Newer_host_edit_supersedes_an_unaccepted_designer_edit()
        {
            var session = CreateSession();
            session.OpenDocument("<Grid />", "MainPage.xaml");
            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            _posted.Clear();
            DesignerDocumentChangedEventArgs? pendingDesignerEdit = null;
            session.DocumentChanged += (_, args) => pendingDesignerEdit = args;
            session.HandleMessage(
                FromDesigner(
                    MessageTypes.DocumentChanged,
                    "<Grid><Label /></Grid>",
                    revision: 11));

            session.OpenDocument("<Grid><Button /></Grid>", "MainPage.xaml");
            Assert.False(session.CanAcceptDesignerEdit(pendingDesignerEdit!));
            bool accepted = session.AcceptDesignerEdit(pendingDesignerEdit!);

            Assert.False(accepted);
            Assert.Equal("<Grid><Button /></Grid>", session.CurrentXaml);
            Assert.DoesNotContain(
                Posted(),
                message => message.Type == MessageTypes.DocumentApplied);
            Assert.Contains(
                Posted(),
                message =>
                    message.Type == MessageTypes.DocumentLoad &&
                    message.Xaml == "<Grid><Button /></Grid>");
        }

        [Fact]
        public void An_echo_of_the_current_xaml_is_not_a_change()
        {
            var session = CreateSession();
            session.OpenDocument("<ContentPage />", "MainPage.xaml");

            var changes = 0;
            session.DocumentChanged += (_, _) => changes++;

            session.HandleMessage(FromDesigner(MessageTypes.DocumentChanged, "<ContentPage />"));

            Assert.Equal(0, changes);
        }

        [Fact]
        public void Manifest_requests_are_surfaced_to_the_host()
        {
            var session = CreateSession();
            var requested = 0;
            session.ManifestsRequested += (_, _) => requested++;

            session.HandleMessage(FromDesigner(MessageTypes.ManifestsRequest));

            Assert.Equal(1, requested);
        }

        [Fact]
        public void Project_control_payload_carries_runtime_and_startup_information()
        {
            var session = CreateSession();
            session.PushManifests(new ProjectControlManifest
            {
                Target = "net10.0-windows10.0.19041.0/win-x64",
                Assemblies =
                {
                    new RuntimeAssemblyDefinition
                    {
                        Path = @"C:\packages\Syncfusion.Maui.Buttons.dll",
                        Package = "Syncfusion.Maui.Buttons",
                        IsRoot = true
                    }
                },
                Packages =
                {
                    new RuntimePackageDefinition
                    {
                        Id = "Syncfusion.Maui.Buttons",
                        Version = "34.2.9"
                    }
                },
                StartupMethods =
                {
                    new PackageStartupMethod
                    {
                        Package = "Syncfusion.Maui.Core",
                        Assembly = "Syncfusion.Maui.Core",
                        Type = "Syncfusion.Maui.Core.Hosting.AppHostBuilderExtensions",
                        Method = "ConfigureSyncfusionCore"
                    }
                }
            });

            var message = Assert.Single(Posted());
            Assert.Equal("net10.0-windows10.0.19041.0/win-x64", message.Target);
            Assert.True(message.Assemblies!.Single().IsRoot);
            RuntimePackageDefinition package = Assert.Single(message.Packages!);
            Assert.Equal(
                "Syncfusion.Maui.Buttons",
                package.Id);
            Assert.Equal("34.2.9", package.Version);
            Assert.Equal("ConfigureSyncfusionCore", message.StartupMethods!.Single().Method);
        }

        [Fact]
        public void Designer_errors_are_surfaced_to_the_host()
        {
            var session = CreateSession();
            string? reported = null;
            session.ErrorReported += (_, message) => reported = message;

            session.HandleMessage(FromDesigner(MessageTypes.DesignerError, message: "Malformed XAML"));

            Assert.Equal("Malformed XAML", reported);
        }

        [Fact]
        public void Only_errors_that_name_a_command_are_command_failures()
        {
            var session = CreateSession();
            var reported = new List<string>();
            var failed = new List<string>();
            session.ErrorReported += (_, message) => reported.Add(message);
            session.CommandFailed += (_, message) => failed.Add(message);

            session.HandleMessage(FromDesigner(MessageTypes.DesignerError, message: "Malformed XAML"));
            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerError,
                Message = "Nothing to unwrap",
                Command = HostCommands.Unwrap
            }));

            Assert.Equal(new[] { "Malformed XAML", "Nothing to unwrap" }, reported);
            Assert.Equal(new[] { "Nothing to unwrap" }, failed);
        }

        [Fact]
        public void Hierarchy_wrap_containers_follow_the_latest_snapshot()
        {
            var session = CreateSession();
            var grid = new DesignerWrapContainer { ControlType = "Microsoft.Maui.Controls.Grid", DisplayName = "Grid" };

            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerHierarchyChanged,
                HierarchyItems = new List<DesignerHierarchyItem>(),
                WrapContainers = new List<DesignerWrapContainer> { grid }
            }));
            Assert.Equal("Grid", Assert.Single(session.HierarchyWrapContainers).DisplayName);

            // An older designer sends none.
            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerHierarchyChanged,
                HierarchyItems = new List<DesignerHierarchyItem>()
            }));
            Assert.Empty(session.HierarchyWrapContainers);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not json")]
        [InlineData("{}")]
        [InlineData("{\"type\":\"something.unknown\"}")]
        public void Malformed_or_unknown_messages_are_ignored(string? json)
        {
            var session = CreateSession();

            var exception = Record.Exception(() => session.HandleMessage(json));

            Assert.Null(exception);
            Assert.Empty(_posted);
        }

        [Fact]
        public void Project_info_follows_the_document_on_every_handshake()
        {
            var session = CreateSession();
            session.OpenDocument("<Grid />", "/work/App/MainPage.xaml");
            session.SetProjectInfo(new DesignerProjectInfo
            {
                ProjectFile = "/work/App/App.csproj",
                AssemblyPath = "/work/App/bin/Debug/net10.0-maccatalyst/App.dll",
                TargetFramework = "net10.0-maccatalyst"
            });
            Assert.Empty(_posted);

            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));

            Assert.Equal(
                new[]
                {
                    MessageTypes.HostReady, MessageTypes.DocumentLoad, MessageTypes.ProjectInfo,
                    MessageTypes.HostReady, MessageTypes.ProjectInfo
                },
                Posted().Select(message => message.Type));
            DesignerMessage info = Posted().Last();
            Assert.Equal("/work/App/App.csproj", info.ProjectFile);
            Assert.Equal("/work/App/bin/Debug/net10.0-maccatalyst/App.dll", info.AssemblyPath);
            Assert.Equal("net10.0-maccatalyst", info.TargetFramework);
            Assert.Null(info.ReferencePaths);
        }

        [Fact]
        public void Project_info_after_a_build_is_sent_at_once()
        {
            var session = CreateSession();
            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            _posted.Clear();

            session.SetProjectInfo(new DesignerProjectInfo { ProjectFile = "C:\\work\\App\\App.csproj" });

            DesignerMessage info = Assert.Single(Posted());
            Assert.Equal(MessageTypes.ProjectInfo, info.Type);
            Assert.Equal("{\"type\":\"project.info\",\"projectFile\":\"C:\\\\work\\\\App\\\\App.csproj\"}", Assert.Single(_posted));
        }

        [Fact]
        public void Host_ready_lists_the_features_the_host_handles()
        {
            var session = new DesignerSession(
                _posted.Add,
                "visual-studio",
                new[] { HostFeatures.RequestBuild, HostFeatures.RevealSymbol, HostFeatures.Diagnostics });

            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));

            DesignerMessage ready = Posted().First();
            Assert.Equal(MessageTypes.HostReady, ready.Type);
            Assert.Equal(new[] { "requestBuild", "revealSymbol", "diagnostics" }, ready.Features);

            _posted.Clear();
            CreateSession().HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            Assert.DoesNotContain("features", _posted[0]);
        }

        [Fact]
        public void Build_requests_are_raised_and_answered_with_project_built()
        {
            var session = CreateSession();
            string? requested = null;
            session.BuildRequested += (_, project) => requested = project;

            session.ReportBuildFinished("/work/App/App.csproj", succeeded: true);
            Assert.Empty(_posted);

            session.HandleMessage(FromDesigner(MessageTypes.DesignerReady));
            session.HandleMessage(DesignerProtocol.Serialize(new DesignerMessage
            {
                Type = MessageTypes.DesignerRequestBuild,
                ProjectFile = "/work/App/App.csproj"
            }));
            session.HandleMessage(FromDesigner(MessageTypes.DesignerRequestBuild));
            _posted.Clear();
            session.ReportBuildFinished("/work/App/App.csproj", succeeded: false, "2 errors");

            Assert.Equal("/work/App/App.csproj", requested);
            DesignerMessage built = Assert.Single(Posted());
            Assert.Equal(
                (MessageTypes.ProjectBuilt, "/work/App/App.csproj", (bool?)false, "2 errors"),
                (built.Type, built.ProjectFile, built.Succeeded, built.Message));
        }

        [Fact]
        public void Symbol_reveals_need_a_type_name()
        {
            var session = CreateSession();
            var revealed = new List<DesignerSymbol>();
            session.SymbolRevealRequested += (_, symbol) => revealed.Add(symbol);

            session.HandleMessage("{\"type\":\"designer.revealSymbol\",\"symbol\":{\"typeName\":\"App.ViewModels.MainViewModel\",\"memberName\":\"SaveCommand\",\"sourceMemberName\":\"Save\",\"sourceMemberKind\":\"method\"}}");
            session.HandleMessage("{\"type\":\"designer.revealSymbol\",\"symbol\":{\"memberName\":\"SaveCommand\"}}");
            session.HandleMessage("{\"type\":\"designer.revealSymbol\"}");

            DesignerSymbol symbol = Assert.Single(revealed);
            Assert.Equal(new[] { "Save", "SaveCommand" }, DesignerSymbols.MemberCandidates(symbol));
            Assert.Equal(SymbolKinds.Method, symbol.SourceMemberKind);
        }

        [Theory]
        [InlineData("App.ViewModels.MainViewModel", "App.ViewModels.MainViewModel")]
        [InlineData("App.Models.Product+Dimensions", "App.Models.Product.Dimensions")]
        [InlineData("App.ViewModels.Box`1", "App.ViewModels.Box")]
        [InlineData("App.Outer`1+Inner`2", "App.Outer.Inner")]
        public void Symbol_type_names_become_source_names(string typeName, string expected)
        {
            Assert.Equal(expected, DesignerSymbols.SourceTypeName(typeName));
        }

        [Fact]
        public void Diagnostics_replace_the_previous_ones()
        {
            var session = CreateSession();
            var received = new List<IReadOnlyList<DesignerBindingDiagnostic>>();
            session.DiagnosticsChanged += (_, diagnostics) => received.Add(diagnostics);

            session.HandleMessage("{\"type\":\"designer.diagnostics\",\"bindingDiagnostics\":[{\"code\":\"UnknownMember\",\"severity\":\"error\",\"message\":\"m\",\"sourceRange\":{\"start\":3,\"end\":9}}]}");
            Assert.Equal((3, 9), (session.Diagnostics.Single().SourceRange.Start, session.Diagnostics.Single().SourceRange.End));
            session.HandleMessage("{\"type\":\"designer.diagnostics\"}");

            Assert.Equal(new[] { 1, 0 }, received.Select(diagnostics => diagnostics.Count));
            Assert.Empty(session.Diagnostics);
        }

        [Fact]
        public void A_session_needs_a_transport()
        {
            Assert.Throws<ArgumentNullException>(() => new DesignerSession(null!, "visual-studio"));
        }
    }
}
