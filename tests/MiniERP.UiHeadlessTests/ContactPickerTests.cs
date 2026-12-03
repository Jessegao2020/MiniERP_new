using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MiniERP.Desktop.Infrastructure;
using MiniERP.Desktop.Views.Quotations;
using MiniERP.Domain;
using Xunit;

namespace MiniERP.UiHeadlessTests;

public sealed class ContactPickerTests
{
    [AvaloniaFact]
    public void Clicking_filter_accepts_text_and_does_not_sort_while_title_sorts()
    {
        WithPicker((window, grid) =>
        {
            var (title, filter) = HeaderParts(grid, "Name");
            var arrow = Assert.Single(title.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Classes.Contains("grid-sort-arrow"));

            Click(window, filter);
            Assert.True(filter.IsFocused);
            window.KeyTextInput("Beta");
            Flush();
            Assert.Equal("Beta", filter.Text);
            Assert.Equal("Beta Test", Assert.Single(Contacts(grid)).Name);
            Assert.True(string.IsNullOrEmpty(arrow.Text));

            filter.Clear();
            Flush();
            Assert.Equal(new[] { "Alpha Test", "Beta Test" }, Contacts(grid).Select(contact => contact.Name));
            Click(window, title);
            Assert.Equal("▲", arrow.Text);
            Click(window, title);
            Assert.Equal("▼", arrow.Text);
            Assert.Equal(new[] { "Beta Test", "Alpha Test" }, Contacts(grid).Select(contact => contact.Name));
        });
    }

    [AvaloniaFact]
    public void Filter_title_and_data_cell_align_before_and_after_resize()
    {
        WithPicker((window, grid) =>
        {
            var (_, filter) = HeaderParts(grid, "Name");
            var initialWidth = filter.Bounds.Width;
            AssertAligned(window, grid);
            window.Width += 120;
            Flush();
            Assert.True(filter.Bounds.Width > initialWidth + 1,
                "The star column should grow after the window is resized.");
            AssertAligned(window, grid);
        });
    }

    [AvaloniaFact]
    public void Production_filter_and_grid_brushes_follow_theme_without_reopening_window()
    {
        WithPicker((window, grid) =>
        {
            var (_, filter) = HeaderParts(grid, "Name");
            ThemeManager.Apply(ThemeManager.Light);
            Flush();
            Assert.Equal(ThemeVariant.Light, filter.ActualThemeVariant);
            Assert.Equal(Color.Parse("#FFFEEF"), Assert.IsAssignableFrom<ISolidColorBrush>(filter.Background).Color);
            Assert.Equal(Color.Parse("#FFFFFF"), Assert.IsAssignableFrom<ISolidColorBrush>(grid.Background).Color);

            ThemeManager.Apply(ThemeManager.Dark);
            Flush();
            Assert.Equal(ThemeVariant.Dark, filter.ActualThemeVariant);
            Assert.Equal(Color.Parse("#383629"), Assert.IsAssignableFrom<ISolidColorBrush>(filter.Background).Color);
            Assert.Equal(Color.Parse("#22252B"), Assert.IsAssignableFrom<ISolidColorBrush>(grid.Background).Color);
        });
    }

    private static void WithPicker(Action<ContactPickerWindow, DataGrid> test)
    {
        var app = Assert.IsType<StylesOnlyApp>(Application.Current);
        Assert.Null(Desktop.App.Services);
        Assert.Empty(Desktop.App.DatabasePath);
        Assert.Empty(Desktop.App.CatalogDatabasePath);
        var originalTheme = app.RequestedThemeVariant;
        var window = new ContactPickerWindow(new[]
        {
            new CustomerContact { Id = 1, Name = "Alpha Test", Title = "Engineering" },
            new CustomerContact { Id = 2, Name = "Beta Test", Title = "Sales" },
        });
        try
        {
            window.Show();
            Flush();
            test(window, Assert.IsType<DataGrid>(window.FindControl<DataGrid>("ContactGrid")));
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = originalTheme;
            Flush();
        }
    }

    private static (Border Title, TextBox Filter) HeaderParts(DataGrid grid, string field)
    {
        var column = Assert.Single(grid.Columns, c => SelectLineGridSupport.GetSortField(c) == field);
        var content = Assert.IsType<Grid>(column.Header);
        var title = Assert.Single(content.Children.OfType<Border>(), border => Equals(border.Tag, field));
        var filter = Assert.Single(content.Children.OfType<TextBox>(), box => Equals(box.Tag, field));
        return (title, filter);
    }

    private static void AssertAligned(Window window, DataGrid grid)
    {
        var (title, filter) = HeaderParts(grid, "Name");
        var header = Assert.Single(filter.GetVisualAncestors().OfType<DataGridColumnHeader>());
        var row = Assert.Single(grid.GetVisualDescendants().OfType<DataGridRow>(),
            row => row.DataContext is CustomerContact { Name: "Alpha Test" });
        var nameCell = Assert.Single(row.GetVisualDescendants().OfType<DataGridCell>(),
            cell => cell.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Alpha Test"));

        Assert.True(header.Bounds.Width > 0);
        var headerLeft = Position(window, header).X;
        foreach (var part in new Control[] { title, filter, nameCell })
        {
            Assert.InRange(Math.Abs(Position(window, part).X - headerLeft), 0, 1);
            Assert.InRange(Math.Abs(part.Bounds.Width - header.Bounds.Width), 0, 1);
        }
        Assert.True(Position(window, filter).Y > Position(window, title).Y);
    }

    private static Point Position(Window window, Control control) =>
        control.TranslatePoint(default, window)
            ?? throw new InvalidOperationException("Expected the control to be laid out inside the picker.");

    private static IEnumerable<CustomerContact> Contacts(DataGrid grid) =>
        Assert.IsAssignableFrom<IEnumerable<CustomerContact>>(grid.ItemsSource);

    private static void Click(Window window, Control control)
    {
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
        var point = Position(window, control) + new Vector(control.Bounds.Width / 2, control.Bounds.Height / 2);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Flush();
    }

    private static void Flush() => Dispatcher.UIThread.RunJobs();
}
