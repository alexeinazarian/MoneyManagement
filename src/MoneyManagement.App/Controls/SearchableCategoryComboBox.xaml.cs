using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;

namespace MoneyManagement.App.Controls;

public sealed class CategorySelectedEventArgs(string category) : EventArgs
{
    public string Category { get; } = category;
}

public partial class SearchableCategoryComboBox : UserControl
{
    public static readonly DependencyProperty CategoriesProperty =
        DependencyProperty.Register(
            nameof(Categories),
            typeof(IEnumerable<string>),
            typeof(SearchableCategoryComboBox),
            new PropertyMetadata(null, OnCategoriesChanged));

    public static readonly DependencyProperty SelectedCategoryProperty =
        DependencyProperty.Register(
            nameof(SelectedCategory),
            typeof(string),
            typeof(SearchableCategoryComboBox),
            new PropertyMetadata(CategoryDefinition.UnknownCategoryName, OnSelectedCategoryChanged));

    public event EventHandler<CategorySelectedEventArgs>? CategorySelected;

    private readonly CategorySearchFilter.SearchSession _session = new();
    private INotifyCollectionChanged? _subscribedCollection;
    private bool _isUpdatingText;
    private bool _selectAllOnFocus;
    private long _lastPopupClosedTick;

    public IEnumerable<string>? Categories
    {
        get => (IEnumerable<string>?)GetValue(CategoriesProperty);
        set => SetValue(CategoriesProperty, value);
    }

    public string SelectedCategory
    {
        get => (string)GetValue(SelectedCategoryProperty);
        set => SetValue(SelectedCategoryProperty, value);
    }

    public SearchableCategoryComboBox()
    {
        InitializeComponent();
        Loaded += (_, _) => RestoreSelectedCategoryText();
        Unloaded += (_, _) => DetachCollectionSubscription();
    }

    private static void OnCategoriesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (SearchableCategoryComboBox)d;
        control.DetachCollectionSubscription();
        if (e.NewValue is INotifyCollectionChanged incc)
        {
            control._subscribedCollection = incc;
            incc.CollectionChanged += control.OnCategoriesCollectionChanged;
        }

        // Only refresh the popup list if it is currently open; never clear SearchTextBox.Text.
        if (control.DropDownPopup.IsOpen)
        {
            control.ApplyFilter(control._session.QueryText);
        }
    }

    private static void OnSelectedCategoryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (SearchableCategoryComboBox)d;
        if (control._session.IsOpen)
        {
            control._session.Cancel();
            control.DropDownPopup.IsOpen = false;
            control.DropDownButton.IsChecked = false;
        }

        control.RestoreSelectedCategoryText();
    }

    private void OnCategoriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (DropDownPopup.IsOpen)
        {
            ApplyFilter(_session.QueryText);
        }
    }

    private void DetachCollectionSubscription()
    {
        if (_subscribedCollection != null)
        {
            _subscribedCollection.CollectionChanged -= OnCategoriesCollectionChanged;
            _subscribedCollection = null;
        }
    }

    private string CurrentCategoryOrUnknown =>
        string.IsNullOrWhiteSpace(SelectedCategory)
            ? CategoryDefinition.UnknownCategoryName
            : SelectedCategory;

    private IEnumerable<string> SafeCategories => Categories ?? [];

    private void OpenDropDown(bool selectAllText)
    {
        _session.Begin(CurrentCategoryOrUnknown, SafeCategories);
        UpdatePopupItems(_session.FilteredCategories, highlightFirstWhenEmpty: false);

        DropDownPopup.IsOpen = true;
        DropDownButton.IsChecked = true;

        if (selectAllText)
        {
            SearchTextBox.SelectAll();
        }
    }

    private void ApplyFilter(string? query)
    {
        _session.UpdateQuery(query, SafeCategories);
        UpdatePopupItems(_session.FilteredCategories, highlightFirstWhenEmpty: !string.IsNullOrWhiteSpace(query));
    }

    private void UpdatePopupItems(List<string> items, bool highlightFirstWhenEmpty)
    {
        DropDownList.ItemsSource = items;

        if (items.Count == 0)
        {
            DropDownList.Visibility = Visibility.Collapsed;
            NoMatchBanner.Text = CategorySearchFilter.NoMatchMessage;
            NoMatchBanner.Visibility = Visibility.Visible;
            DropDownList.SelectedIndex = -1;
            return;
        }

        NoMatchBanner.Visibility = Visibility.Collapsed;
        DropDownList.Visibility = Visibility.Visible;

        if (highlightFirstWhenEmpty)
        {
            DropDownList.SelectedIndex = 0;
            DropDownList.ScrollIntoView(items[0]);
        }
        else
        {
            var currentIndex = items.FindIndex(c =>
                string.Equals(c, CurrentCategoryOrUnknown, StringComparison.Ordinal));
            DropDownList.SelectedIndex = currentIndex;
            if (currentIndex >= 0)
            {
                DropDownList.ScrollIntoView(items[currentIndex]);
            }
        }
    }

    private void CommitSelection(string chosen)
    {
        var (committed, result) = _session.Commit(chosen);
        DropDownPopup.IsOpen = false;
        DropDownButton.IsChecked = false;

        if (!committed)
        {
            RestoreSelectedCategoryText();
            return;
        }

        SetTextSilently(result);
        SearchTextBox.CaretIndex = SearchTextBox.Text.Length;

        if (!string.Equals(result, CurrentCategoryOrUnknown, StringComparison.Ordinal))
        {
            CategorySelected?.Invoke(this, new CategorySelectedEventArgs(result));
        }
    }

    private void CancelAndClose()
    {
        _session.Cancel();
        DropDownPopup.IsOpen = false;
        DropDownButton.IsChecked = false;
        RestoreSelectedCategoryText();
    }

    private void RestoreSelectedCategoryText()
    {
        SetTextSilently(CurrentCategoryOrUnknown);
    }

    private void SetTextSilently(string text)
    {
        _isUpdatingText = true;
        try
        {
            if (!string.Equals(SearchTextBox.Text, text, StringComparison.Ordinal))
            {
                SearchTextBox.Text = text;
            }
        }
        finally
        {
            _isUpdatingText = false;
        }
    }

    private void SearchTextBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!SearchTextBox.IsKeyboardFocusWithin)
        {
            // Keep the click from immediately collapsing SelectAll after focus arrives.
            _selectAllOnFocus = true;
            e.Handled = true;
            SearchTextBox.Focus();
            OpenDropDown(selectAllText: true);
        }
        else if (!DropDownPopup.IsOpen)
        {
            OpenDropDown(selectAllText: false);
        }
    }

    private void SearchTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_selectAllOnFocus)
        {
            _selectAllOnFocus = false;
            SearchTextBox.SelectAll();
        }
    }

    private void SearchTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!DropDownPopup.IsOpen)
        {
            _session.Cancel();
            RestoreSelectedCategoryText();
        }
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingText)
        {
            return;
        }

        if (!_session.IsOpen)
        {
            _session.Begin(CurrentCategoryOrUnknown, SafeCategories);
            DropDownPopup.IsOpen = true;
            DropDownButton.IsChecked = true;
        }

        ApplyFilter(SearchTextBox.Text);
    }

    private void SearchTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                if (!DropDownPopup.IsOpen)
                {
                    OpenDropDown(selectAllText: true);
                }
                else if (_session.FilteredCategories.Count > 0)
                {
                    var next = DropDownList.SelectedIndex < _session.FilteredCategories.Count - 1
                        ? DropDownList.SelectedIndex + 1
                        : 0;
                    DropDownList.SelectedIndex = next;
                    DropDownList.ScrollIntoView(_session.FilteredCategories[next]);
                }
                e.Handled = true;
                break;

            case Key.Up:
                if (DropDownPopup.IsOpen && _session.FilteredCategories.Count > 0)
                {
                    var prev = DropDownList.SelectedIndex > 0
                        ? DropDownList.SelectedIndex - 1
                        : _session.FilteredCategories.Count - 1;
                    DropDownList.SelectedIndex = prev;
                    DropDownList.ScrollIntoView(_session.FilteredCategories[prev]);
                    e.Handled = true;
                }
                break;

            case Key.Enter:
                if (DropDownPopup.IsOpen)
                {
                    if (DropDownList.SelectedItem is string chosen)
                    {
                        CommitSelection(chosen);
                    }
                    else
                    {
                        CancelAndClose();
                    }
                    e.Handled = true;
                }
                break;

            case Key.Escape:
                if (DropDownPopup.IsOpen || !string.Equals(SearchTextBox.Text, CurrentCategoryOrUnknown, StringComparison.Ordinal))
                {
                    CancelAndClose();
                    e.Handled = true;
                }
                break;

            case Key.Tab:
                if (DropDownPopup.IsOpen)
                {
                    CancelAndClose();
                }
                break;
        }
    }

    private void DropDownButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DropDownPopup.IsOpen)
        {
            _lastPopupClosedTick = Environment.TickCount64;
        }
    }

    private void DropDownButton_Click(object sender, RoutedEventArgs e)
    {
        if (Environment.TickCount64 - _lastPopupClosedTick < 250)
        {
            DropDownButton.IsChecked = false;
            CancelAndClose();
            return;
        }

        if (DropDownPopup.IsOpen)
        {
            CancelAndClose();
        }
        else
        {
            SearchTextBox.Focus();
            OpenDropDown(selectAllText: true);
        }
    }

    private void DropDownList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(DropDownList, e.OriginalSource as DependencyObject) is ListBoxItem item &&
            item.DataContext is string chosen)
        {
            CommitSelection(chosen);
            e.Handled = true;
        }
    }

    private void DropDownPopup_Closed(object? sender, EventArgs e)
    {
        _lastPopupClosedTick = Environment.TickCount64;
        DropDownButton.IsChecked = false;
        if (_session.IsOpen)
        {
            _session.Cancel();
            RestoreSelectedCategoryText();
        }
    }
}
