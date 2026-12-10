// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.editor

import dev.mauidesigner.rider.protocol.DesignerSymbols
import dev.mauidesigner.rider.protocol.Symbol
import dev.mauidesigner.rider.protocol.SymbolKinds
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class SymbolLocatorTest {

    private val viewModel = """
        using CommunityToolkit.Mvvm.ComponentModel;
        using CommunityToolkit.Mvvm.Input;

        namespace App.ViewModels;

        /// <summary>Edits the title (see _title) and saves it with SaveAsync().</summary>
        public partial class MainViewModel(IDataService service) : ObservableObject
        {
            // _title backs Title; SaveAsync( below saves it. class Fake { }
            [ObservableProperty]
            [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
            private string _title = "Hello { world } class Other {";

            [ObservableProperty]
            public partial string Name { get; set; }

            private int _count, _total;

            private readonly IDataService _service = service;

            [RelayCommand(CanExecute = nameof(CanSave))]
            private async Task SaveAsync()
            {
                var text = ${'$'}"Saving {Title} {{literal}} {(Name is null ? "none" : "}")}";
                string Local() => "local functions are not members";
                await _service.SaveAsync(text);
            }

            private bool CanSave() => !string.IsNullOrEmpty(Title);

            public Task<IReadOnlyList<T>> LoadAsync<T>(int count) where T : class, new() => Task.FromResult<IReadOnlyList<T>>([]);

            public (int Done, int Left) Progress() => (_count, _total);

            public string Summary => ${'$'}"{Title}: {Name}";

            public Item Selected { get; set; } = new Item { Count = 1 };

            public event EventHandler? Saved;

            public string this[int index] => Name;

            public partial class Item
            {
                public int Count { get; set; }
            }
        }
    """.trimIndent()

    @Test
    fun `finds CommunityToolkit source members, generated members fall back to them`() {
        assertMember(viewModel, "App.ViewModels.MainViewModel", "_title", "_title = ")
        assertMember(viewModel, "App.ViewModels.MainViewModel", "Name", "Name { get")
        assertMember(viewModel, "App.ViewModels.MainViewModel", "SaveAsync", "SaveAsync()\n")
        assertMember(viewModel, "App.ViewModels.MainViewModel", "CanSave", "CanSave() =>")

        val command = Symbol("App.ViewModels.MainViewModel", "App", "SaveCommand", "SaveAsync", SymbolKinds.METHOD)
        assertEquals(
            viewModel.indexOf("SaveAsync()\n"),
            SymbolLocator.locate(listOf("vm" to viewModel), DesignerSymbols.sourceTypeName(command.typeName), DesignerSymbols.memberCandidates(command))?.second,
        )
    }

    @Test
    fun `finds fields, generic methods, tuple methods, expression-bodied and initialized properties, events`() {
        val type = "App.ViewModels.MainViewModel"
        assertMember(viewModel, type, "_count", "_count,")
        assertMember(viewModel, type, "_total", "_total;")
        assertMember(viewModel, type, "_service", "_service = service")
        assertMember(viewModel, type, "LoadAsync", "LoadAsync<T>")
        assertMember(viewModel, type, "Progress", "Progress()")
        assertMember(viewModel, type, "Summary", "Summary =>")
        assertMember(viewModel, type, "Selected", "Selected {")
        assertMember(viewModel, type, "Saved", "Saved;")
        assertMember(viewModel, "App.ViewModels.MainViewModel.Item", "Count", "Count { get")
    }

    @Test
    fun `comments, strings, method bodies and local functions declare nothing`() {
        val members = SymbolLocator.declarations(viewModel).first { it.name == "App.ViewModels.MainViewModel" }.members.keys
        assertEquals(
            listOf("_title", "Name", "_count", "_total", "_service", "SaveAsync", "CanSave", "LoadAsync", "Progress", "Summary", "Selected", "Saved"),
            members.toList(),
        )
        assertEquals(
            listOf("App.ViewModels.MainViewModel", "App.ViewModels.MainViewModel.Item"),
            SymbolLocator.declarations(viewModel).map { it.name },
        )
    }

    @Test
    fun `a member that is not declared falls back to the type, an unknown type to nothing`() {
        val found = SymbolLocator.locate(listOf("vm" to viewModel), "App.ViewModels.MainViewModel", listOf("Missing"))
        assertEquals("vm" to viewModel.indexOf("MainViewModel(IDataService"), found)
        assertNull(SymbolLocator.locate(listOf("vm" to viewModel), "App.ViewModels.Other", listOf("_title")))
        assertNull(SymbolLocator.locate(listOf("vm" to viewModel), "MainViewModel", emptyList()), "names are namespace-qualified")
    }

    private val models = """
        namespace App.Models
        {
            [Serializable]
            public record Product(string Name, decimal Price)
            {
                public record struct Dimensions(double Width, double Height);

                public Dimensions Size { get; init; }
            }

            public sealed class Box<T> : IBox where T : class, new()
            {
                public T? Value { get; set; }

                public Box(T value) : this() => Value = value;
            }

            internal interface IShop
            {
                void Buy(Product product);
                global::System.Threading.Tasks.Task<int> CountAsync();
            }

            namespace Inner
            {
                struct Point { public int X, Y; }
            }
        }

        namespace App.Other { class Product { public string Name = ""; } }

        enum Plain { A, B }
    """.trimIndent()

    @Test
    fun `block namespaces, nested and generic types, records, structs, interfaces and enums`() {
        assertEquals(
            listOf(
                "App.Models.Product", "App.Models.Product.Dimensions", "App.Models.Box", "App.Models.IShop",
                "App.Models.Inner.Point", "App.Other.Product", "Plain",
            ),
            SymbolLocator.declarations(models).map { it.name },
        )
        assertType(models, DesignerSymbols.sourceTypeName("App.Models.Product+Dimensions"), "Dimensions(double")
        assertType(models, DesignerSymbols.sourceTypeName("App.Models.Box`1"), "Box<T>")
        assertMember(models, "App.Models.Product", "Size", "Size {")
        assertMember(models, "App.Models.Box", "Value", "Value { get")
        assertMember(models, "App.Models.IShop", "Buy", "Buy(")
        assertMember(models, "App.Models.IShop", "CountAsync", "CountAsync(")
        assertMember(models, "App.Models.Inner.Point", "Y", "Y;")
        assertMember(models, "App.Other.Product", "Name", "Name = \"\"")
        // A positional record's properties are its parameters: Go to shows the record.
        assertType(models, "App.Models.Product", "Product(string Name")
    }

    @Test
    fun `verbatim, raw and character literals, preprocessor lines and verbatim identifiers`() {
        val text = "namespace N;\n" +
            "/* public class Hidden { void Save() {} } */\n" +
            "public class Real\n" +
            "{\n" +
            "    private string _v = @\"verbatim \"\" class Hidden { \";\n" +
            "    private string _r = \"\"\"\n        class Hidden { \"quoted\" }\n        \"\"\";\n" +
            "    private char _q = '\"';\n" +
            "    private char _b = '{';\n" +
            "#if DEBUG\n" +
            "    private int _debugOnly;\n" +
            "#endif\n" +
            "    public string @class { get; set; }\n" +
            "}\n"
        val declarations = SymbolLocator.declarations(text)
        assertEquals(listOf("N.Real"), declarations.map { it.name })
        assertEquals(listOf("_v", "_r", "_q", "_b", "_debugOnly", "class"), declarations.single().members.keys.toList())
    }

    @Test
    fun `partial types span files, and every file is searched for a member before falling back to the type`() {
        val first = """
            namespace App;
            public partial class MainViewModel : ObservableObject
            {
                [ObservableProperty] private string _title = "";
            }
        """.trimIndent()
        val second = """
            namespace App
            {
                partial class MainViewModel
                {
                    [RelayCommand] private void Save() { }
                    public string Title => _title.ToUpperInvariant();
                }
            }
        """.trimIndent()
        val files = listOf("MainViewModel.cs" to first, "MainViewModel.Commands.cs" to second)
        assertEquals("MainViewModel.Commands.cs" to second.indexOf("Save()"), SymbolLocator.locate(files, "App.MainViewModel", listOf("Save", "SaveCommand")))
        // The source member wins over a member of the same name in another file.
        assertEquals("MainViewModel.cs" to first.indexOf("_title"), SymbolLocator.locate(files, "App.MainViewModel", listOf("_title", "Title")))
        assertEquals("MainViewModel.Commands.cs" to second.indexOf("Title =>"), SymbolLocator.locate(files, "App.MainViewModel", listOf("Title")))
        assertEquals("MainViewModel.cs" to first.indexOf("MainViewModel :"), SymbolLocator.locate(files, "App.MainViewModel", emptyList()))
    }

    private fun assertMember(text: String, type: String, member: String, at: String) {
        val expected = text.indexOf(at)
        check(expected >= 0) { "'$at' is not in the text" }
        assertEquals("f" to expected, SymbolLocator.locate(listOf("f" to text), type, listOf(member)), "$type.$member")
    }

    private fun assertType(text: String, type: String, at: String) {
        val expected = text.indexOf(at)
        check(expected >= 0) { "'$at' is not in the text" }
        assertEquals("f" to expected, SymbolLocator.locate(listOf("f" to text), type, emptyList()), type)
    }
}
