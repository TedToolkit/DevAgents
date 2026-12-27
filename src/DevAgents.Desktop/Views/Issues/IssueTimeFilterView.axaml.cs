// -----------------------------------------------------------------------
// <copyright file="IssueTimeFilterView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueTimeFilterView : UserControl
{
    public IssueTimeFilterView()
    {
        InitializeComponent();
        StartDatePicker.SelectedDate = DateTime.Today;
        EndDatePicker.SelectedDate = DateTime.Today;
        UpdateAvailability();
    }

    public event EventHandler<IssueQueryOption>? Applied;

    public void Initialize(string query)
    {
        var token = IssueQuery.Tokenize(query).LastOrDefault(item =>
            !item.Qualifier.StartsWith('-', StringComparison.Ordinal) && IssueQuery.IsTimeQualifier(item.Qualifier));
        if (token is null || !IssueDateFilter.TryParse(token.Value, out var filter))
        {
            return;
        }

        TimeFieldSelector.SelectedIndex = token.Qualifier.Equals("updated", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        var comparison = filter.Last is not null ? ".." : filter.Operator.TrimStart('=');
        ComparisonSelector.SelectedItem = ComparisonSelector.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => Equals(item.Tag, comparison));
        StartDatePicker.SelectedDate = filter.First.ToDateTime(TimeOnly.MinValue);
        EndDatePicker.SelectedDate = (filter.Last ?? filter.First).ToDateTime(TimeOnly.MinValue);
        UpdateAvailability();
    }

    private string SelectedField
    {
        get
        {
            return (TimeFieldSelector.SelectedItem as ComboBoxItem)?.Tag as string ?? "created";
        }
    }

    private string SelectedComparison
    {
        get
        {
            return (ComparisonSelector.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        }
    }

    private void ComparisonChanged(object? sender, SelectionChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(UpdateAvailability);
    }

    private void DateChanged(object? sender, SelectionChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(UpdateAvailability);
    }

    private void InvalidDateEntered(object? sender, CalendarDatePickerDateValidationErrorEventArgs args)
    {
        ApplyTimeFilterButton.IsEnabled = false;
    }

    private void UpdateAvailability()
    {
        if (StartDatePicker is null || EndDatePicker is null || ApplyTimeFilterButton is null || InvalidRangeMessage is null)
        {
            return;
        }

        var between = SelectedComparison == "..";
        EndDatePicker.IsVisible = between;
        var start = StartDatePicker.SelectedDate;
        var end = EndDatePicker.SelectedDate;
        var invalidRange = between && start is { } first && end is { } last && first.Date > last.Date;
        InvalidRangeMessage.IsVisible = invalidRange;
        ApplyTimeFilterButton.IsEnabled = start is not null && (!between || (end is not null && !invalidRange));
    }

    private void QuickDate(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string daysText, }
            || !int.TryParse(daysText, NumberStyles.None, CultureInfo.InvariantCulture, out var days))
        {
            return;
        }

        var date = DateOnly.FromDateTime(DateTime.Today.AddDays(-days));
        var filter = new IssueDateFilter(date, null, days == 0 ? "" : ">=");
        Applied?.Invoke(this, new(SelectedField, filter.Query));
    }

    private void ApplyDate(object? sender, RoutedEventArgs args)
    {
        UpdateAvailability();
        if (!ApplyTimeFilterButton.IsEnabled || StartDatePicker.SelectedDate is not { } start)
        {
            return;
        }

        DateOnly? end = SelectedComparison == ".." && EndDatePicker.SelectedDate is { } last
            ? DateOnly.FromDateTime(last) : null;
        var filter = new IssueDateFilter(DateOnly.FromDateTime(start), end, end is not null ? "" : SelectedComparison);
        Applied?.Invoke(this, new(SelectedField, filter.Query));
    }
}