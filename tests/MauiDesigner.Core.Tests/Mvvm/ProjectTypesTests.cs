using System.Collections.Immutable;
using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.Core.Tests.Mvvm;

public sealed class ProjectTypesTests
{
    private readonly ProjectTypes _types = ContosoApp.Load();

    [Fact]
    public void Toolkit_observable_properties_are_members_including_inherited_ones()
    {
        DataTypeInfo main = Describe("MainViewModel");

        Assert.True(main.IsComplete);
        Assert.True(main.NotifiesPropertyChanged);
        AssertMember(main, "Name", "string", MemberOrigin.ObservableProperty, writable: true);
        AssertMember(main, "SelectedProduct", "Product", MemberOrigin.ObservableProperty, writable: true);
        AssertMember(main, "Quantity", "int", MemberOrigin.ObservableProperty, writable: true);
        AssertMember(main, "IsBusy", "bool", MemberOrigin.ObservableProperty, writable: true);
        AssertMember(main, "IsNotBusy", "bool", MemberOrigin.Declared, writable: false);
        Assert.Equal(ContosoApp.ViewModel("BaseViewModel"), main.FindMember("Title")!.DeclaringType);
    }

    [Fact]
    public void Relay_commands_are_commands_with_their_parameter_type_and_asyncness()
    {
        DataTypeInfo main = Describe("MainViewModel");

        DataTypeMember save = main.FindMember("SaveCommand")!;
        Assert.Equal((DataMemberKind.Command, MemberOrigin.RelayCommand, null, false),
            (save.Kind, save.Origin, save.CommandParameterType, save.IsAsyncCommand));
        Assert.True(main.FindMember("RefreshCommand")!.IsAsyncCommand);
        Assert.Equal(ContosoApp.Model("Product"), main.FindMember("DeleteCommand")!.CommandParameterType);
        DataTypeMember open = main.FindMember("OpenCommand")!;
        Assert.Equal((true, ContosoApp.Model("Product")), (open.IsAsyncCommand, open.CommandParameterType));
        DataTypeMember help = main.FindMember("HelpCommand")!;
        Assert.Equal((DataMemberKind.Command, MemberOrigin.Declared), (help.Kind, help.Origin));
        Assert.Equal(
            ["DeleteCommand", "HelpCommand", "OpenCommand", "RefreshCommand", "SaveCommand"],
            main.Commands.Select(command => command.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Collections_know_their_item_type_also_through_a_derived_collection_class()
    {
        DataTypeInfo main = Describe("MainViewModel");

        Assert.All(
            [("Products", "Product"), ("Featured", "Product"), ("Categories", "Category")],
            pair =>
            {
                DataTypeMember member = main.FindMember(pair.Item1)!;
                Assert.Equal(DataMemberKind.Collection, member.Kind);
                Assert.Equal(ContosoApp.Model(pair.Item2), member.ItemType);
            });
        Assert.Equal(DataMemberKind.Value, main.FindMember("Name")!.Kind);
    }

    [Fact]
    public void Only_public_instance_properties_are_members()
    {
        DataTypeInfo main = Describe("MainViewModel");

        Assert.Null(main.FindMember("Version"));
        Assert.Null(main.FindMember("Secret"));
        Assert.False(main.FindMember("Count")!.IsWritable);
    }

    [Fact]
    public void Members_of_toolkit_base_classes_are_read_from_the_toolkit_assembly()
    {
        DataTypeInfo profile = Describe("ProfileViewModel");
        DataTypeInfo inbox = Describe("InboxViewModel");

        Assert.True(profile.IsComplete);
        Assert.NotNull(profile.FindMember("HasErrors"));
        AssertMember(profile, "Email", "string", MemberOrigin.ObservableProperty, writable: true);
        Assert.NotNull(inbox.FindMember("IsActive"));
    }

    [Fact]
    public void Hand_written_view_models_and_plain_models_are_described()
    {
        DataTypeInfo settings = Describe("SettingsViewModel");
        DataTypeInfo? product = _types.Describe(ContosoApp.Model("Product"));

        Assert.True(settings.NotifiesPropertyChanged);
        Assert.Equal(DataMemberKind.Command, settings.FindMember("ResetCommand")!.Kind);
        Assert.NotNull(product);
        Assert.False(product.NotifiesPropertyChanged);
        Assert.Equal(["Category", "InStock", "Name", "Price"], product.Members.Select(member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal("decimal", product.FindMember("Price")!.Type.DisplayName);
    }

    [Fact]
    public void View_model_candidates_are_concrete_notifying_classes_but_not_pages()
    {
        Assert.Equal(
            ["InboxViewModel", "MainViewModel", "ProductDetailsPageViewModel", "ProfileViewModel", "SettingsViewModel"],
            _types.ViewModels.Select(type => type.Name));
    }

    [Fact]
    public void Page_constructors_list_their_parameter_types()
    {
        ClrTypeName mainPage = _types.FindType("Contoso.App.Views", "MainPage", null)!;

        Assert.Equal(ContosoApp.ViewModel("MainViewModel"), Assert.Single(Assert.Single(_types.Constructors(mainPage))));
    }

    [Fact]
    public void Xmlns_definitions_of_the_project_are_read()
    {
        Assert.Contains(
            new XmlnsDefinition("http://schemas.microsoft.com/dotnet/maui/global", ContosoApp.ViewModels, "Contoso.App"),
            _types.XmlnsDefinitions);
    }

    [Fact]
    public void Unknown_types_are_not_described()
    {
        Assert.Null(_types.Describe(ContosoApp.ViewModel("MissingViewModel")));
        Assert.Null(_types.FindType(ContosoApp.ViewModels, "MissingViewModel", null));
    }

    [Fact]
    public void Without_reference_assemblies_well_known_types_still_classify_members_but_the_type_is_incomplete()
    {
        string directory = Directory.CreateTempSubdirectory("mauidesigner-mvvm-").FullName;
        try
        {
            string assembly = Path.Combine(directory, "Contoso.App.dll");
            File.Copy(ContosoApp.AssemblyPath, assembly);
            ProjectTypes types = ProjectTypes.Load([assembly], []);

            DataTypeInfo main = types.Describe(ContosoApp.ViewModel("MainViewModel"))!;

            Assert.False(main.IsComplete);
            Assert.Equal(DataMemberKind.Command, main.FindMember("SaveCommand")!.Kind);
            Assert.Equal(ContosoApp.Model("Product"), main.FindMember("OpenCommand")!.CommandParameterType);
            Assert.Equal(ContosoApp.Model("Product"), main.FindMember("Featured")!.ItemType);
            Assert.Contains(ContosoApp.ViewModel("MainViewModel"), types.ViewModels);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Generic_supertypes_are_found_with_their_type_arguments()
    {
        ClrTypeName productList = ContosoApp.ViewModel("ProductList");

        Assert.Equal(
            new ClrTypeName("System.Collections.Generic.IEnumerable`1", [ContosoApp.Model("Product")]),
            _types.FindSupertype(productList, "System.Collections.Generic.IEnumerable`1"));
        Assert.True(_types.IsAssignableTo(productList, "System.Collections.Specialized.INotifyCollectionChanged"));
        Assert.False(_types.IsAssignableTo(productList, "System.Windows.Input.ICommand"));
    }

    [Fact]
    public void Generated_members_lead_to_the_declarations_they_come_from()
    {
        ClrTypeName main = ContosoApp.ViewModel("MainViewModel");

        Assert.Equal(new GeneratorSource("_selectedProduct", GeneratorSourceKind.Field), _types.GeneratorSourceOf(main, "SelectedProduct"));
        Assert.Equal(new GeneratorSource("Name", GeneratorSourceKind.Property), _types.GeneratorSourceOf(main, "Name"));
        Assert.Equal(new GeneratorSource("Save", GeneratorSourceKind.Method), _types.GeneratorSourceOf(main, "SaveCommand"));
        Assert.Equal(new GeneratorSource("RefreshAsync", GeneratorSourceKind.Method), _types.GeneratorSourceOf(main, "RefreshCommand"));
        Assert.Null(_types.GeneratorSourceOf(main, "HelpCommand"));
        Assert.Null(_types.GeneratorSourceOf(main, "Products"));
    }

    [Fact]
    public void A_symbol_names_the_type_that_declares_the_member()
    {
        ClrTypeName main = ContosoApp.ViewModel("MainViewModel");

        Assert.Equal(
            new ViewModelSymbol("Contoso.App.ViewModels.BaseViewModel", "Contoso.App", "Title", new GeneratorSource("_title", GeneratorSourceKind.Field)),
            _types.SymbolOf(main, "Title"));
        Assert.Equal(new ViewModelSymbol("Contoso.App.ViewModels.MainViewModel", "Contoso.App", "HelpCommand", null), _types.SymbolOf(main, "HelpCommand"));
        Assert.Equal(new ViewModelSymbol("Contoso.App.ViewModels.MainViewModel", "Contoso.App", null, null), _types.SymbolOf(main));
        Assert.Null(_types.SymbolOf(ContosoApp.ViewModel("Missing")));
    }

    [Fact]
    public void Data_type_candidates_are_the_public_types_that_are_not_controls()
    {
        ImmutableArray<ClrTypeName> candidates = _types.DataTypeCandidates;

        Assert.Contains(ContosoApp.Model("Product"), candidates);
        Assert.Contains(ContosoApp.Model("Category"), candidates);
        Assert.Contains(ContosoApp.ViewModel("MainViewModel"), candidates);
        Assert.DoesNotContain(new ClrTypeName("Contoso.App.Views.MainPage"), candidates);
        Assert.DoesNotContain(candidates, type => type.FullName.Contains('<', StringComparison.Ordinal));
    }

    [Fact]
    public void The_maui_version_is_the_one_the_project_was_compiled_against()
    {
        Assert.Equal(new Version(10, 0, 0, 0), _types.MauiVersion);
    }

    [Theory]
    [InlineData("_title", "Title")]
    [InlineData("m_title", "Title")]
    [InlineData("title", "Title")]
    [InlineData("__isBusy", "IsBusy")]
    public void Observable_property_names(string field, string property) =>
        Assert.Equal(property, ToolkitNames.ObservableProperty(field));

    [Theory]
    [InlineData("Save", "SaveCommand")]
    [InlineData("SaveAsync", "SaveCommand")]
    [InlineData("OnSave", "SaveCommand")]
    [InlineData("Online", "OnlineCommand")]
    [InlineData("Async", "AsyncCommand")]
    public void Relay_command_names(string method, string command) =>
        Assert.Equal(command, ToolkitNames.RelayCommand(method));

    private DataTypeInfo Describe(string viewModel) =>
        _types.Describe(ContosoApp.ViewModel(viewModel)) ?? throw new Xunit.Sdk.XunitException($"{viewModel} not found");

    private static void AssertMember(DataTypeInfo type, string name, string displayType, MemberOrigin origin, bool writable)
    {
        DataTypeMember member = type.FindMember(name) ?? throw new Xunit.Sdk.XunitException($"{name} not found");
        Assert.Equal((displayType, origin, writable), (member.Type.DisplayName, member.Origin, member.IsWritable));
    }
}
