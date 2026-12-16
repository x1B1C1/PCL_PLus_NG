// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shapes;
using PCLLF.Wpf.Glass;
using PCLLF.Wpf.Motion;
using PCLCS.Applications;
using Path = System.Windows.Shapes.Path;

namespace PCL;

/// <summary>Native glass view for the loader tasks and their transfer metrics.</summary>
internal sealed class GlassTaskManagerPage : ContentControl
{
    private readonly TaskManagerApplicationService _service;
    private readonly GlassPageResources _resources;
    private readonly StackPanel _cardsPanel = new();
    private readonly TextBlock _empty;
    private readonly Dictionary<int, TaskCard> _cards = new();
    private readonly Dictionary<int, TaskManagerItem> _items = new();
    private bool _primed;
    private bool _frameWatchSubscribed;
    private int _activeMetricCount;
    private double _activeMetricProgress;
    private DispatcherOperation? _fullRefreshOperation;
    internal GlassTaskSidebar Sidebar { get; } = new();
    internal ScrollViewer Scroll { get; }
    internal TaskTransferMetrics Metrics { get; private set; }
    internal bool HasItems => _cards.Count > 0;

    internal GlassTaskManagerPage(TaskManagerApplicationService service)
    {
        _service = service;
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Resources.MergedDictionaries.Add(GlassPageResources.GetSharedResources());
        _resources = new GlassPageResources(this);
        _empty = PlainText("当前没有进行中的任务");
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.Margin = new Thickness(0, 24, 0, 0);
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
        var stack = new StackPanel();
        stack.Children.Add(_empty);
        stack.Children.Add(_cardsPanel);
        Scroll = new ScrollViewer
        {
            Content = stack,
            Style = StyleOf("GlassPresentationScrollViewer"),
            Margin = new Thickness(0, 6, 0, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Content = Scroll;
        Loaded += (_, _) => _resources.ApplyPalette();
    }

    internal void Open()
    {
        _primed = false;
        Scroll.ScrollToTop();
        _service.ResetRates();
        if (!_frameWatchSubscribed && GlassRefreshDiagnostics.IsEnabled) {
            CompositionTarget.Rendering += OnCompositionRendering;
            _frameWatchSubscribed = true;
        }
        GlassRefreshDiagnostics.BeginTaskFrameWatch();
        Refresh(includeStages: false);
        if (_fullRefreshOperation is not { Status: DispatcherOperationStatus.Pending })
            _fullRefreshOperation = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
                _fullRefreshOperation = null;
                Refresh();
            }));
    }

    internal void Leave() {
        if (_frameWatchSubscribed) {
            CompositionTarget.Rendering -= OnCompositionRendering;
            _frameWatchSubscribed = false;
        }
        GlassRefreshDiagnostics.EndTaskFrameWatch();
    }

    private static void OnCompositionRendering(object? sender, EventArgs args) =>
        GlassRefreshDiagnostics.RecordTaskFrame();

    internal void RefreshPalette() => _resources.ApplyPalette();

    internal void Refresh() => Refresh(includeStages: true);

    /// <summary>Applies the task notifications received since the previous frame.</summary>
    internal void ApplyChanges(IReadOnlyList<TaskManagerChange> changes) {
        if (changes.Count == 0) return;
        bool touched = false;
        bool reconcile = false;
        var pending = new Dictionary<int, ModLoader.LoaderBase>();
        var removed = new HashSet<int>();
        foreach (TaskManagerChange change in changes) {
            if (change.Kind == TaskManagerChangeKind.Reconcile) {
                reconcile = true;
                continue;
            }
            if (change.Task is not { } task) continue;
            int taskId = task.Uuid;
            switch (change.Kind) {
                case TaskManagerChangeKind.Added:
                case TaskManagerChangeKind.Changed:
                    removed.Remove(taskId);
                    pending[taskId] = task;
                    break;
                case TaskManagerChangeKind.Retiring:
                    if (!change.Keep || !_service.IsVisibleTask(task)) {
                        pending.Remove(taskId);
                        removed.Add(taskId);
                    } else {
                        removed.Remove(taskId);
                        pending[taskId] = task;
                    }
                    break;
                case TaskManagerChangeKind.Removed:
                    pending.Remove(taskId);
                    removed.Add(taskId);
                    break;
            }
        }
        foreach (int taskId in removed) {
            if (_cards.ContainsKey(taskId)) touched = true;
            RemoveCard(taskId);
        }
        bool added = false;
        foreach (ModLoader.LoaderBase task in pending.Values.OrderByDescending(task => task.Uuid)) {
            if (!_service.IsVisibleTask(task)) {
                if (_cards.ContainsKey(task.Uuid)) touched = true;
                RemoveCard(task.Uuid);
                continue;
            }
            Upsert(task, _service.ReadItem(task, includeStages: true), ref added);
            touched = true;
        }
        if (reconcile) {
            RefreshHeads();
            touched = false;
        }
        if (touched) FinishUpdate();
    }

    /// <summary>Lightweight reconciliation for the shell's safety-net tick; stages stay untouched.</summary>
    internal void RefreshHeads() {
        Reconcile(_service.ReadItems(includeStages: false), includeStages: false, startAnimation: false);
    }

    private void Refresh(bool includeStages) {
        if (_fullRefreshOperation is { Status: DispatcherOperationStatus.Pending } pending) {
            pending.Abort();
            _fullRefreshOperation = null;
        }
        RefreshPalette();
        IReadOnlyList<TaskManagerItem> items = _service.ReadItems(includeStages);
        if (!includeStages) {
            items = items.Select(item => _items.TryGetValue(item.Task.Id, out TaskManagerItem previous)
                ? item with { Stages = previous.Stages } : item).ToArray();
        }
        var present = items.Select(item => item.Task.Id).ToHashSet();
        foreach (int id in _cards.Keys.Where(id => !present.Contains(id)).ToArray()) RemoveCard(id);
        _activeMetricCount = 0;
        _activeMetricProgress = 0;

        var added = new List<UIElement>();
        for (int index = 0; index < items.Count; index++)
        {
            TaskManagerItem item = items[index];
            if (!_cards.TryGetValue(item.Task.Id, out TaskCard? card))
            {
                card = new TaskCard(this, item.Task);
                _cards.Add(item.Task.Id, card);
                _cardsPanel.Children.Insert(index, card.View);
                added.Add(card.View);
            }
            card.Update(item, this, includeStages);
            _items[item.Task.Id] = item;
            AddMetric(item);
        }

        if (_primed && added.Count > 0) StaggeredEntrance.Play(added);
        _primed = true;
        _empty.Visibility = HasItems ? Visibility.Collapsed : Visibility.Visible;
        FinishUpdate();
    }

    private void Reconcile(IReadOnlyList<TaskManagerItem> items, bool includeStages, bool startAnimation) {
        if (!includeStages) {
            items = items.Select(item => _items.TryGetValue(item.Task.Id, out TaskManagerItem previous)
                ? item with { Stages = previous.Stages } : item).ToArray();
        }
        var present = items.Select(item => item.Task.Id).ToHashSet();
        foreach (int id in _cards.Keys.Where(id => !present.Contains(id)).ToArray()) RemoveCard(id);
        _activeMetricCount = 0;
        _activeMetricProgress = 0;
        var added = new List<UIElement>();
        foreach (TaskManagerItem item in items) {
            if (!_cards.ContainsKey(item.Task.Id)) {
                var card = new TaskCard(this, item.Task);
                _cards.Add(item.Task.Id, card);
                _cardsPanel.Children.Insert(InsertIndex(item.Task.Id), card.View);
                added.Add(card.View);
                card.Update(item, this, includeStages);
            } else {
                _cards[item.Task.Id].Update(item, this, includeStages);
            }
            _items[item.Task.Id] = item;
            AddMetric(item);
        }
        if (startAnimation && _primed && added.Count > 0) StaggeredEntrance.Play(added);
        _primed = true;
        FinishUpdate();
    }

    private void Upsert(ModLoader.LoaderBase task, TaskManagerItem item, ref bool added) {
        int taskId = item.Task.Id;
        if (!_cards.TryGetValue(taskId, out TaskCard? card)) {
            card = new TaskCard(this, item.Task);
            _cards.Add(taskId, card);
            _cardsPanel.Children.Insert(InsertIndex(taskId), card.View);
            added = true;
        }
        card.Update(item, this, updateStages: true);
        if (_items.TryGetValue(taskId, out TaskManagerItem? previous)) RemoveMetric(previous);
        _items[taskId] = item;
        AddMetric(item);
    }

    private int InsertIndex(int taskId) {
        int index = 0;
        foreach (int existing in _items.Keys) if (existing > taskId) index++;
        return index;
    }

    private void RemoveCard(int taskId) {
        if (_cards.Remove(taskId, out TaskCard? card)) _cardsPanel.Children.Remove(card.View);
        if (_items.Remove(taskId, out TaskManagerItem? item)) RemoveMetric(item);
    }

    private void FinishUpdate() {
        _empty.Visibility = HasItems ? Visibility.Collapsed : Visibility.Visible;
        Metrics = _service.SampleTransfers(_activeMetricCount, _activeMetricProgress);
        Sidebar.Refresh(Metrics);
    }

    private static bool IsMetricTask(TaskManagerItem item) =>
        item.Task.State is ApplicationTaskState.Waiting or ApplicationTaskState.Running ||
        item.Task.WorkloadActive == true;

    private void AddMetric(TaskManagerItem item) {
        if (!IsMetricTask(item)) return;
        _activeMetricCount++;
        _activeMetricProgress += item.Task.Progress;
    }

    private void RemoveMetric(TaskManagerItem item) {
        if (!IsMetricTask(item)) return;
        _activeMetricCount--;
        _activeMetricProgress -= item.Task.Progress;
    }

    private Style StyleOf(string key) => _resources.Style(key);
    private TextBlock PlainText(string? text) => _resources.Text(text);

    private static readonly Geometry TaskDoneGlyph = TaskGlyph("M1,5 L4,8 10,1");
    private static readonly Geometry TaskFailedGlyph = TaskGlyph("M1,1 L9,9 M9,1 L1,9");
    private static Geometry TaskGlyph(string data) { Geometry geometry = Geometry.Parse(data); geometry.Freeze(); return geometry; }

    /// <summary>One live task: title, state, aggregate progress, cancel and a row per sub-task.</summary>
    private sealed class TaskCard
    {
        private readonly int _taskId;
        private readonly TextBlock _title, _state, _percent, _error;
        private readonly Button _cancel;
        private readonly SlimBar _progress;
        private readonly StackPanel _rows = new() { Margin = new Thickness(0, 12, 0, 0) };
        private readonly List<TaskRow> _stages = new();
        internal FrameworkElement View { get; }

        internal TaskCard(GlassTaskManagerPage owner, ApplicationTaskSnapshot task)
        {
            _taskId = task.Id;
            _title = owner.PlainText(task.Name); _title.FontSize = 15; _title.FontWeight = FontWeights.SemiBold; _title.TextTrimming = TextTrimming.CharacterEllipsis; _title.VerticalAlignment = VerticalAlignment.Center;
            _title.TextWrapping = TextWrapping.NoWrap;
            _title.ToolTip = task.Name;
            _state = owner.PlainText(string.Empty); _state.FontSize = 12; _state.Margin = new Thickness(10, 0, 0, 0); _state.VerticalAlignment = VerticalAlignment.Center; _state.TextWrapping = TextWrapping.NoWrap;
            _state.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _percent = owner.PlainText(string.Empty); _percent.FontSize = 13; _percent.FontWeight = FontWeights.SemiBold; _percent.VerticalAlignment = VerticalAlignment.Center; _percent.Margin = new Thickness(12, 0, 8, 0);
            _cancel = new Button { Content = "取消", Style = owner.StyleOf("GlassPresentationButton"), Height = 28, MinHeight = 28, Padding = new Thickness(12, 0, 12, 0), FontSize = 12.5 };
            AutomationProperties.SetName(_cancel, "取消任务：" + task.Name);
            _cancel.Click += (_, _) => owner._service.CloseOrCancel(_taskId);

            var heading = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(_state, Dock.Right);
            heading.Children.Add(_state);
            heading.Children.Add(_title);

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(heading);
            Grid.SetColumn(_percent, 1); header.Children.Add(_percent);
            Grid.SetColumn(_cancel, 2); header.Children.Add(_cancel);

            _progress = new SlimBar { Margin = new Thickness(0, 12, 0, 0) };

            _error = owner.PlainText(string.Empty); _error.TextWrapping = TextWrapping.Wrap; _error.Margin = new Thickness(0, 12, 0, 0); _error.Cursor = System.Windows.Input.Cursors.Hand;
            _error.ToolTip = "单击复制错误详情";
            _error.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationDanger");
            _error.MouseLeftButtonDown += (_, _) => { ModBase.ClipboardSet(_error.Text, false); ModMain.Hint("已复制错误详情！", ModMain.HintType.Green); };

            var stack = new StackPanel();
            stack.Children.Add(header); stack.Children.Add(_progress); stack.Children.Add(_error); stack.Children.Add(_rows);
            View = GlassPageResources.Plate(stack, new Thickness(0, 0, 0, 12));
            AutomationProperties.SetName(View, task.Name ?? string.Empty);
        }

        internal void Update(TaskManagerItem item, GlassTaskManagerPage owner, bool updateStages)
        {
            ApplicationTaskSnapshot task = item.Task;
            if (_title.Text != task.Name)
            {
                _title.Text = task.Name;
                _title.ToolTip = task.Name;
                AutomationProperties.SetName(View, task.Name);
                AutomationProperties.SetName(_cancel, "管理任务：" + task.Name);
            }
            double progress = Math.Clamp(task.Progress, 0, 1);
            _progress.Value = progress;
            bool failed = task.State == ApplicationTaskState.Failed;
            string percent = failed ? string.Empty : Math.Floor(progress * 100) + "%";
            if (_percent.Text != percent) _percent.Text = percent;
            string state = item.Cancelling ? "取消中" : task.State switch
            {
                ApplicationTaskState.Waiting => "等待中",
                ApplicationTaskState.Running => "进行中",
                ApplicationTaskState.Failed => "失败",
                ApplicationTaskState.Succeeded => "已完成",
                _ => "已取消"
            };
            if (_state.Text != state) _state.Text = state;
            Visibility progressVisibility = failed ? Visibility.Collapsed : Visibility.Visible;
            if (_progress.Visibility != progressVisibility) _progress.Visibility = progressVisibility;
            Visibility errorVisibility = failed ? Visibility.Visible : Visibility.Collapsed;
            if (_error.Visibility != errorVisibility) _error.Visibility = errorVisibility;
            string error = item.Error ?? string.Empty;
            if (_error.Text != error) _error.Text = error;
            string action = failed ? "关闭" : "取消";
            if (!Equals(_cancel.Content, action)) _cancel.Content = action;
            if (_cancel.IsEnabled != item.CanClose) _cancel.IsEnabled = item.CanClose;
            if (!Equals(_cancel.ToolTip, item.ActionHint)) _cancel.ToolTip = item.ActionHint;

            if (!updateStages) return;
            while (_stages.Count > item.Stages.Count)
            {
                _stages.RemoveAt(_stages.Count - 1);
                _rows.Children.RemoveAt(_rows.Children.Count - 1);
            }
            for (int index = 0; index < item.Stages.Count; index++)
            {
                if (index == _stages.Count)
                {
                    var stage = new TaskRow(owner);
                    _stages.Add(stage);
                    _rows.Children.Add(stage.View);
                }
                _stages[index].Update(item.Stages[index]);
            }
            _rows.Visibility = _stages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Sub-task row: a state mark (check, percentage, waiting dots or cross) and the step name.</summary>
    private sealed class TaskRow
    {
        private readonly Path _glyph;
        private readonly TextBlock _percent, _name, _detail;
        private readonly Grid _waiting;
        internal FrameworkElement View { get; }

        private TaskStage? _current;
        private bool? _active;
        private bool? _glyphSucceeded;

        internal TaskRow(GlassTaskManagerPage owner)
        {
            var grid = new Grid { MinHeight = 26 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            _glyph = new Path { Width = 11, Height = 10, Stretch = Stretch.Uniform, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _percent = owner.PlainText(string.Empty); _percent.FontSize = 12; _percent.FontWeight = FontWeights.SemiBold; _percent.HorizontalAlignment = HorizontalAlignment.Center; _percent.VerticalAlignment = VerticalAlignment.Center; _percent.TextWrapping = TextWrapping.NoWrap;
            _waiting = new Grid { Width = 18, Height = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            for (int dot = 0; dot < 3; dot++)
            {
                var ellipse = new Ellipse { Width = 4, Height = 4, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(dot * 7, 0, 0, 0) };
                ellipse.SetResourceReference(Shape.FillProperty, "GlassPresentationSecondary");
                _waiting.Children.Add(ellipse);
            }
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
            _name = owner.PlainText(string.Empty); _name.FontSize = 13; _name.VerticalAlignment = VerticalAlignment.Center; _name.TextTrimming = TextTrimming.CharacterEllipsis;
            _detail = owner.PlainText(string.Empty); _detail.FontSize = 11.5; _detail.Margin = new Thickness(0, 2, 0, 0); _detail.Visibility = Visibility.Collapsed;
            _detail.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            content.Children.Add(_name); content.Children.Add(_detail);
            grid.Children.Add(_glyph); grid.Children.Add(_percent); grid.Children.Add(_waiting);
            Grid.SetColumn(content, 1); grid.Children.Add(content);
            View = grid;
        }

        internal void Update(TaskStage stage)
        {
            if (stage == _current) return;
            _current = stage;
            if (_name.Text != stage.Name) _name.Text = stage.Name;
            bool active = stage.State is TaskStageState.Running or TaskStageState.Cancelling;
            if (_active != active) {
                _active = active;
                _name.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                _name.SetResourceReference(TextBlock.ForegroundProperty, active ? "GlassPresentationText" : "GlassPresentationSecondary");
            }
            string? badge = stage.State switch
            {
                TaskStageState.Running when stage.Progress is double progress => Math.Floor(Math.Clamp(progress, 0, 1) * 100) + "%",
                TaskStageState.Running => "进行中",
                TaskStageState.AwaitingConfirmation => "待确认",
                TaskStageState.Cancelling => "取消中",
                TaskStageState.Canceled => "已取消",
                TaskStageState.Skipped => "跳过",
                TaskStageState.NotRun => "未执行",
                _ => null
            };
            bool done = stage.State == TaskStageState.Succeeded;
            bool failed = stage.State == TaskStageState.Failed;
            Visibility glyphVisibility = done || failed ? Visibility.Visible : Visibility.Collapsed;
            if (_glyph.Visibility != glyphVisibility) _glyph.Visibility = glyphVisibility;
            if (done || failed)
            {
                if (_glyphSucceeded != done) {
                    _glyphSucceeded = done;
                    _glyph.Data = done ? TaskDoneGlyph : TaskFailedGlyph;
                    _glyph.SetResourceReference(Shape.StrokeProperty, done ? "GlassPresentationText" : "GlassPresentationDanger");
                }
            } else {
                _glyphSucceeded = null;
            }
            string badgeText = badge ?? string.Empty;
            if (_percent.Text != badgeText) _percent.Text = badgeText;
            Visibility percentVisibility = badge is null ? Visibility.Collapsed : Visibility.Visible;
            if (_percent.Visibility != percentVisibility) _percent.Visibility = percentVisibility;
            Visibility waitingVisibility = stage.State == TaskStageState.Waiting ? Visibility.Visible : Visibility.Collapsed;
            if (_waiting.Visibility != waitingVisibility) _waiting.Visibility = waitingVisibility;
            string detail = stage.Detail?.Trim() ?? string.Empty;
            if (_detail.Text != detail) _detail.Text = detail;
            Visibility detailVisibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_detail.Visibility != detailVisibility) _detail.Visibility = detailVisibility;
        }
    }

    /// <summary>Rounded 4 px progress line: neutral track, accent fill that glides to each new value.</summary>
    private sealed class SlimBar : Grid
    {
        private readonly ScaleTransform _fill = new(0, 1);
        private readonly SpringMotion? _motion;
        private double _value;

        internal SlimBar()
        {
            Height = 4;
            var track = new Border { CornerRadius = new CornerRadius(2) };
            track.SetResourceReference(Border.BackgroundProperty, "GlassPresentationTrack");
            var fill = new Border { CornerRadius = new CornerRadius(2), RenderTransform = _fill, RenderTransformOrigin = new Point(0, .5) };
            fill.SetResourceReference(Border.BackgroundProperty, "GlassPresentationAccent");
            Children.Add(track); Children.Add(fill);
            _motion = new SpringMotion(this, 0, value => _fill.ScaleX = Math.Clamp(value, 0, 1), new SpringParameters(.4, 1));
        }

        internal double Value
        {
            get => _value;
            set { if (Math.Abs(_value - value) < .0005) return; _value = value; _motion?.Retarget(value); }
        }
    }
}

/// <summary>Transfer metrics and progress for the task manager sidebar.</summary>
internal sealed class GlassTaskSidebar : Grid
{
    private readonly TextBlock _percent;
    private readonly Border _fill;
    private readonly ScaleTransform _fillScale = new(0, 1);
    private readonly SpringMotion _motion;
    private readonly Dictionary<string, TextBlock> _values = new();
    private double _target = -1;
    private TaskTransferMetrics _lastMetrics;
    private bool _hasMetrics;

    internal GlassTaskSidebar()
    {
        Margin = new Thickness(12, 4, 12, 0);
        // Top: overall progress at its own size. Below: the metrics share all remaining height equally, as tiles.
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        var head = new StackPanel();
        head.Children.Add(Caption("总进度"));
        _percent = Value(28); _percent.Margin = new Thickness(0, 2, 0, 0);
        head.Children.Add(_percent);
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 10, 0, 14) };
        var track = new Border { CornerRadius = new CornerRadius(2) };
        track.SetResourceReference(Border.BackgroundProperty, "GlassOutlineBrush");
        _fill = new Border { CornerRadius = new CornerRadius(2), RenderTransform = _fillScale, RenderTransformOrigin = new Point(0, .5) };
        _fill.SetResourceReference(Border.BackgroundProperty, "GlassAccentBrush");
        bar.Children.Add(track); bar.Children.Add(_fill);
        head.Children.Add(bar);
        Children.Add(head);

        var tiles = new Grid();
        Grid.SetRow(tiles, 1);
        string[] names = { "下载速度", "读取速度", "写入速度", "剩余文件" };
        for (int index = 0; index < names.Length; index++)
        {
            tiles.RowDefinitions.Add(new RowDefinition { MinHeight = 52 });
            var tile = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, index == names.Length - 1 ? 12 : 8) };
            tile.SetResourceReference(Border.BackgroundProperty, "GlassSelectedBrush");
            var content = new Grid { VerticalAlignment = VerticalAlignment.Center };
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(Caption(names[index]));
            TextBlock value = Value(20); value.Margin = new Thickness(0, 2, 0, 0); value.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(value, 1); content.Children.Add(value);
            tile.Child = content;
            Grid.SetRow(tile, index); tiles.Children.Add(tile);
            _values[names[index]] = value;
        }
        Children.Add(tiles);
        _motion = new SpringMotion(this, 0, value => _fillScale.ScaleX = Math.Clamp(value, 0, 1), new SpringParameters(.4, 1));
    }

    private static TextBlock Caption(string text)
    {
        var caption = new TextBlock { Text = text, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "GlassSecondaryTextBrush");
        return caption;
    }

    private static TextBlock Value(double size)
    {
        var value = new TextBlock { Text = "-", FontSize = size, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        value.SetResourceReference(TextBlock.ForegroundProperty, "GlassTextBrush");
        return value;
    }

    internal void Refresh(TaskTransferMetrics metrics)
    {
        if (_hasMetrics && metrics == _lastMetrics) return;
        _hasMetrics = true;
        _lastMetrics = metrics;
        double value = metrics.Progress;
        SetText(_percent, value >= 1 ? "100 %" : (value * 100).ToString("F2") + " %");
        SetText(_values["下载速度"], StringUtils.FormatByteSize(metrics.DownloadRate) + "/s");
        SetText(_values["读取速度"], StringUtils.FormatByteSize(metrics.ReadRate) + "/s");
        SetText(_values["写入速度"], StringUtils.FormatByteSize(metrics.WriteRate) + "/s");
        SetText(_values["剩余文件"], metrics.RemainingFiles + (metrics.DownloadCountEstimated ? "*" : ""));
        if (Math.Abs(value - _target) < .0005) return;
        _target = value;
        _motion.Retarget(value);
    }

    private static void SetText(TextBlock block, string text) {
        if (block.Text != text) block.Text = text;
    }
}
