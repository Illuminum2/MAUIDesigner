using System.ComponentModel;
using System.Linq;

using MauiDesigner.Host.Protocol;

using Xunit;

namespace MauiDesigner.Host.Tests
{
    public sealed class DesignerSelectionProxyTests
    {
        [Fact]
        public void Exposes_typed_properties_and_forwards_edits()
        {
            string? changedName = null;
            string? changedValue = null;
            var snapshot = new DesignerSelectionSnapshot
            {
                SelectionCount = 1,
                ElementId = "button-1",
                DisplayName = "Button",
                Properties =
                {
                    new DesignerPropertySnapshot
                    {
                        Name = "IsEnabled",
                        Value = "true",
                        ValueType = typeof(bool).FullName!,
                        Category = "Behavior"
                    }
                }
            };
            var proxy = new DesignerSelectionProxy(
                snapshot,
                (name, value) =>
                {
                    changedName = name;
                    changedValue = value;
                });

            PropertyDescriptor property = Assert.Single(
                ((ICustomTypeDescriptor)proxy).GetProperties().Cast<PropertyDescriptor>());

            Assert.Equal(typeof(bool), property.PropertyType);
            Assert.Equal(true, property.GetValue(proxy));
            Assert.Equal("Behavior", property.Category);

            property.SetValue(proxy, false);

            Assert.Equal("IsEnabled", changedName);
            Assert.Equal("False", changedValue);
            Assert.Equal(false, property.GetValue(proxy));
        }

        [Fact]
        public void Grid_definitions_expose_the_visual_studio_modal_editor()
        {
            string? changedValue = null;
            var snapshot = new DesignerSelectionSnapshot
            {
                SelectionCount = 1,
                ElementId = "grid-1",
                DisplayName = "Grid",
                Properties =
                {
                    new DesignerPropertySnapshot
                    {
                        Name = "RowDefinitions",
                        Value = "Auto,*",
                        ValueType = "Microsoft.Maui.Controls.RowDefinitionCollection",
                        Category = "Layout"
                    }
                }
            };
            var proxy = new DesignerSelectionProxy(
                snapshot,
                (_, value) => changedValue = value,
                typeof(object));

            PropertyDescriptor property = Assert.Single(
                ((ICustomTypeDescriptor)proxy).GetProperties().Cast<PropertyDescriptor>());
            Assert.Equal(typeof(DesignerSelectionProxy), property.ComponentType);
            Assert.Equal(typeof(DesignerGridDefinitionValue), property.PropertyType);
            Assert.Equal("(Collection)", property.GetValue(proxy)!.ToString());

            property.SetValue(
                proxy,
                new DesignerGridDefinitionValue("1*,Auto"));

            Assert.Equal("1*,Auto", changedValue);
        }

        [Fact]
        public void Enum_properties_expose_an_exclusive_dropdown_and_forward_selection()
        {
            string? changedValue = null;
            var snapshot = new DesignerSelectionSnapshot
            {
                SelectionCount = 1,
                ElementId = "label-1",
                DisplayName = "Label",
                Properties =
                {
                    new DesignerPropertySnapshot
                    {
                        Name = "HorizontalOptions",
                        Value = "Fill",
                        ValueType = "Microsoft.Maui.Controls.LayoutOptions",
                        Category = "Layout",
                        EnumValues = new() { "Start", "Center", "End", "Fill" }
                    }
                }
            };
            var proxy = new DesignerSelectionProxy(
                snapshot,
                (_, value) => changedValue = value);

            PropertyDescriptor property = Assert.Single(
                ((ICustomTypeDescriptor)proxy).GetProperties().Cast<PropertyDescriptor>());
            TypeConverter converter = property.Converter;

            Assert.True(converter.GetStandardValuesSupported());
            Assert.True(converter.GetStandardValuesExclusive());
            Assert.Equal(
                new[] { "Start", "Center", "End", "Fill" },
                converter.GetStandardValues()!
                    .Cast<DesignerEnumValue>()
                    .Select(value => value.Value));

            property.SetValue(proxy, new DesignerEnumValue("Center"));

            Assert.Equal("Center", changedValue);
        }

        [Fact]
        public void Unset_properties_show_their_default_and_cannot_be_reset()
        {
            var proxy = new DesignerSelectionProxy(
                Snapshot(new DesignerPropertySnapshot
                {
                    Name = "IsVisible",
                    ValueType = typeof(bool).FullName!,
                    IsSet = false,
                    DefaultValue = "True"
                }),
                (_, _) => Assert.Fail("Showing a property must not edit it."));

            PropertyDescriptor property = Assert.Single(
                ((ICustomTypeDescriptor)proxy).GetProperties().Cast<PropertyDescriptor>());

            Assert.Equal(true, property.GetValue(proxy));
            Assert.False(property.CanResetValue(proxy));
            Assert.False(property.ShouldSerializeValue(proxy));
        }

        [Fact]
        public void Set_properties_are_bold_and_reset_reports_a_null_value()
        {
            string? changedName = null;
            string? changedValue = "unchanged";
            var proxy = new DesignerSelectionProxy(
                Snapshot(new DesignerPropertySnapshot
                {
                    Name = "IsVisible",
                    Value = "False",
                    ValueType = typeof(bool).FullName!,
                    IsSet = true,
                    DefaultValue = "True"
                }),
                (name, value) =>
                {
                    changedName = name;
                    changedValue = value;
                });

            PropertyDescriptor property = Assert.Single(
                ((ICustomTypeDescriptor)proxy).GetProperties().Cast<PropertyDescriptor>());
            Assert.Equal(false, property.GetValue(proxy));
            Assert.True(property.ShouldSerializeValue(proxy));
            Assert.True(property.CanResetValue(proxy));

            property.ResetValue(proxy);

            Assert.Equal("IsVisible", changedName);
            Assert.Null(changedValue);
            Assert.Equal(true, property.GetValue(proxy));
            Assert.False(property.CanResetValue(proxy));
        }

        [Fact]
        public void Without_is_set_a_property_with_a_value_counts_as_set()
        {
            var proxy = new DesignerSelectionProxy(
                Snapshot(
                    new DesignerPropertySnapshot { Name = "Text", Value = "Hi" },
                    new DesignerPropertySnapshot { Name = "Placeholder" }),
                (_, _) => { });

            PropertyDescriptor[] properties =
                ((ICustomTypeDescriptor)proxy).GetProperties().Cast<PropertyDescriptor>().ToArray();

            Assert.True(properties[0].CanResetValue(proxy));
            Assert.False(properties[1].CanResetValue(proxy));
        }

        [Fact]
        public void Grid_definitions_can_be_reset_through_the_reflected_properties()
        {
            string? changedValue = "unchanged";
            var proxy = new DesignerSelectionProxy(
                Snapshot(
                    new DesignerPropertySnapshot
                    {
                        Name = "RowDefinitions",
                        Value = "Auto,*",
                        ValueType = "Microsoft.Maui.Controls.RowDefinitionCollection",
                        IsSet = true
                    },
                    new DesignerPropertySnapshot
                    {
                        Name = "ColumnDefinitions",
                        ValueType = "Microsoft.Maui.Controls.ColumnDefinitionCollection",
                        IsSet = false
                    }),
                (_, value) => changedValue = value,
                typeof(object));

            PropertyDescriptorCollection properties = ((ICustomTypeDescriptor)proxy).GetProperties();
            PropertyDescriptor rows = properties["RowDefinitions"]!;
            Assert.True(rows.CanResetValue(proxy));
            Assert.False(properties["ColumnDefinitions"]!.CanResetValue(proxy));

            rows.ResetValue(proxy);

            Assert.Null(changedValue);
            Assert.False(rows.CanResetValue(proxy));
        }

        private static DesignerSelectionSnapshot Snapshot(params DesignerPropertySnapshot[] properties)
        {
            var snapshot = new DesignerSelectionSnapshot
            {
                SelectionCount = 1,
                ElementId = "e1",
                DisplayName = "Grid"
            };
            snapshot.Properties.AddRange(properties);
            return snapshot;
        }
    }
}
