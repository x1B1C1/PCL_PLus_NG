// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PCLPlus.Core.Diagnostics;
using PCLPlus.Core.Hosting;
using PCLPlus.Core.Multiplayer;
using PCLPlus.Core.Multiplayer.PlusLink;
using PCLPlus.Core.Settings;
using PCLLF.Wpf.Glass;
using PCLLF.Wpf.Motion;
using Path = System.Windows.Shapes.Path;

namespace PCL;

/// <summary>Renders Terracotta state and invokes the lobby controller directly.</summary>
internal sealed partial class GlassTerracottaPage : ContentControl, IDisposable
{
    internal TerracottaLobbyController Controller { get; }
    private readonly TerracottaLobbyView _view;
    private readonly GlassPageResources _resources;
    private readonly Action _requestSidebarRefresh;
    private DispatcherOperation? _queuedRefresh;
    private bool _active, _refreshing, _disposed;

    internal GlassTerracottaPage(FormMain owner, Action requestSidebarRefresh)
    {
        Controller = new TerracottaLobbyController(owner);
        _requestSidebarRefresh = requestSidebarRefresh;
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Resources.MergedDictionaries.Add(GlassPageResources.GetSharedResources());
        _resources = new GlassPageResources(this);
        _view = new TerracottaLobbyView(this, Controller);
        Content = new ScrollEdgeFade(_view.Root);
        Loaded += (_, _) => Refresh();
    }

    internal ScrollViewer Scroll => _view.Root;

    internal void Open()
    {
        _active = true;
        Scroll.ScrollToTop();
        Controller.BeginObserving();
        Refresh();
    }

    internal void Leave()
    {
        _active = false;
        _queuedRefresh?.Abort();
        _queuedRefresh = null;
        Controller.EndObserving();
    }

    internal void RefreshPalette() => _resources.ApplyPalette();

    internal void Refresh()
    {
        if (!_active || _disposed || _refreshing) return;
        _refreshing = true;
        try
        {
            RefreshPalette();
            _view.Pull();
        }
        finally { _refreshing = false; }
    }

    private void QueueRefresh()
    {
        if (!_active || _disposed || _queuedRefresh?.Status == DispatcherOperationStatus.Pending) return;
        _queuedRefresh = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            _queuedRefresh = null;
            Refresh();
            _requestSidebarRefresh();
        }));
    }

    public void Dispose()
    {
        if (_disposed) return;
        Leave();
        _disposed = true;
        _view.Dispose();
        Controller.OnLauncherExit();
    }

    private bool Live(FrameworkElement _) => _active && !_disposed;
    private Style StyleOf(string key) => _resources.Style(key);
    private void TextStyle(TextBlock text) => text.Style = StyleOf("GlassPresentationTextStyle");
    private TextBlock PlainText(string text) => _resources.Text(text);
    private TextBlock Note(string text, double size) => _resources.Note(text, size);
    private StackPanel Section(string title, string note) => _resources.Section(title, note);
    private static Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private Button ActionButton(string text, Action invoke, bool accent = false)
    {
        var button = new Button { Content = text, Style = StyleOf(accent ? "GlassPresentationAccentButton" : "GlassPresentationButton"), MinWidth = 72, Height = 32,
            Padding = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => { if (Live(button)) { invoke(); Refresh(); } };
        return button;
    }

    internal IReadOnlyList<GlassSidebarItem> SidebarItems()
    {
        bool lobby = Controller.Section == TerracottaLobbyController.LobbySection.Lobby;
        return [
            new() {
                Label = "创建房间", IconData = "F0 M3,3 H21 V21 H3 Z M5,5 V19 H19 V5 Z M11,7 H13 V11 H17 V13 H13 V17 H11 V13 H7 V11 H11 Z",
                IsEnabled = !_disposed, IsProminent = true, IsSelected = lobby && Controller.Flow == TerracottaLobbyController.LobbyFlow.Create,
                Invoked = () => ChooseLinkMode(create: true)
            },
            new() {
                Label = "加入房间", IconData = "M11,3 H21 V21 H11 V19 H19 V5 H11 Z M2,11 H12 L8.5,7.5 L10,6 L16,12 L10,18 L8.5,16.5 L12,13 H2 Z",
                IsEnabled = !_disposed, IsProminent = true, IsSelected = lobby && Controller.Flow == TerracottaLobbyController.LobbyFlow.Join,
                Invoked = () => ChooseLinkMode(create: false)
            },
            new() {
                Label = "组件更新", IconData = "M11,3 H13 V13.2 L16.6,9.6 L18,11 L12,17 L6,11 L7.4,9.6 L11,13.2 Z M4,19 H20 V21 H4 Z",
                IsEnabled = !_disposed, IsSelected = !lobby, Invoked = () => Controller.ShowSection(TerracottaLobbyController.LobbySection.Updates)
            },
            new() {
                Label = "IPv6 直连",
                Detail = PlusKernel.Current.Initialized && PlusKernel.Current.PlusLink.Role == PlusLinkRole.Host
                    ? PlusKernel.Current.PlusLink.DisplayCode
                    : "未创建房间",
                ToolTip = "IPv6 直连房间回执码，点击可复制",
                IconData = "M3.5,8.5 C7,4.5 17,4.5 20.5,8.5 M6.5,12.5 C9,9.8 15,9.8 17.5,12.5 M9.5,16.5 C10.8,15.2 13.2,15.2 14.5,16.5",
                IsEnabled = !_disposed,
                Invoked = () => CopyOrCreateIpv6Code()
            }
        ];
    }

    private void CopyOrCreateIpv6Code()
    {
        if (_disposed) return;
        PlusKernel kernel = PlusKernel.Current;
        if (kernel.Initialized && kernel.PlusLink.Role == PlusLinkRole.Host)
        {
            string code = kernel.PlusLink.DisplayCode ?? "";
            try
            {
                Clipboard.SetText(code);
                ModMain.Hint("回执码已复制：" + code);
            }
            catch (Exception ex)
            {
                PlusLog.Warning("联机", "复制 IPv6 回执码失败：" + ex.Message);
                ModMain.Hint("剪贴板不可用，请手动复制回执码。");
            }
            return;
        }
        ChooseLinkMode(create: true);
    }

    private void ChooseLinkMode(bool create)
    {
        if (_disposed) return;
        int choice = ModMain.MyMsgBox(
            create ? "请选择用哪种方式创建房间：陶瓦联机由中转服务器转发，IPv6 直连依赖公网 IPv6 地址。" :
                     "请选择用哪种方式加入好友的世界：陶瓦联机使用房间码，IPv6 直连将使用公网地址。",
            "选择联机方式", "陶瓦联机", "IPv6 直连");
        if (choice == 1)
        {
            if (!PlusKernel.Current.Initialized)
            {
                ModMain.Hint("PCL_Plus 业务内核尚未就绪。");
                return;
            }
            if (!Controller.CanChooseFlow)
            {
                ModMain.Hint("请先退出当前房间，再选择联机方式。");
                return;
            }
            Controller.ChooseFlow(create ? TerracottaLobbyController.LobbyFlow.Create : TerracottaLobbyController.LobbyFlow.Join);
            Refresh();
        }
        else if (choice == 2)
        {
            if (create) _view.ShowIpv6Prepare();
            else _view.ShowIpv6Join();
        }
    }

    private sealed class TerracottaLobbyView : IDisposable
    {
        private const double Halo = 136, Ring = Halo / 2 - 12;
        private const string CheckGlyph = "M6.5,12.5 L10.5,16.5 L17.5,8";
        private const string AlertGlyph = "M12,6.5 V13 M12,17 V17.1";
        private static readonly Geometry NetworkGlyph = BuildNetworkGlyph();
        private static readonly Geometry OrbitArc = Arc(.26);

        private readonly GlassTerracottaPage _owner;
        private readonly TerracottaLobbyController _page;
        internal ScrollViewer Root { get; }
        private readonly StackPanel _stack = new() { Margin = new Thickness(0, 6, 0, 18) };

        // ---- Hero ----
        private readonly StackPanel _hero = new() { Margin = new Thickness(0, 14, 0, 6) };
        private readonly Grid _halo = new() { Width = Halo, Height = Halo, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        private readonly Ellipse _glow = new();
        private readonly ScaleTransform _glowScale = new(1, 1);
        private readonly Path _arc = new() { StrokeThickness = 3.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0, Data = OrbitArc };
        private readonly RotateTransform _arcTurn = new();
        private readonly Path _mark = new() { Data = NetworkGlyph, Width = 54, Height = 54, Stretch = Stretch.Uniform, StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransformOrigin = new Point(.5, .5) };
        private readonly ScaleTransform _markScale = new(1, 1);
        private readonly Grid _badge = new() { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 18, 18), RenderTransformOrigin = new Point(.5, .5) };
        private readonly Ellipse _badgeFace = new() { StrokeThickness = 3 };
        private readonly Path _badgeGlyph = new() { Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        private readonly ScaleTransform _badgeScale = new(0, 0);
        private readonly Border _chip = new() { CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 3, 12, 4), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, BorderThickness = new Thickness(1) };
        private readonly Ellipse _chipDot = new() { Width = 7, Height = 7, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _chipText, _title, _detail, _error;
        private readonly TranslateTransform _titleShift = new();

        // ---- Hero: share ticket (in a room) and code field (join) ----
        private readonly Border _ticket = new() { CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 12, 12, 12), Margin = new Thickness(0, 20, 0, 0), MaxWidth = 500, BorderThickness = new Thickness(1) };
        private readonly TextBlock _shareLabel, _shareText;
        private readonly Button _copy;
        private DateTime _copiedAt = DateTime.MinValue;
        private readonly Grid _codeRow = new() { Margin = new Thickness(0, 20, 0, 0), MaxWidth = 500 };
        private readonly TextBox _codeBox;
        private readonly Button _paste;

        // ---- Hero: actions ----
        private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
        private readonly Button _enable, _create, _join, _cancel, _back, _launchGuest, _leave;

        // ---- Guide and members ----
        private readonly FrameworkElement _hostGuide, _joinGuide, _membersPlate;
        private readonly StepRow[] _hostSteps, _joinSteps;
        private readonly TextBlock _membersCount;
        private readonly StackPanel _members = new();
        private string _membersSignature = "";

        // ---- Footer ----
        private readonly Button _uninstall;
        private readonly TextBlock _uninstallDot;

        // ---- IPv6 直连（PCL_Plus 内核，与陶瓦同状态机） ----
        private readonly FrameworkElement _ipv6Plate;
        private readonly TextBlock _ipv6Status, _ipv6Title, _ipv6Detail, _ipv6Hint, _ipv6JoinError, _ipv6ReadyCode, _ipv6MembersCount;
        private readonly Button _ipv6Toggle, _ipv6Refresh, _ipv6JoinButton, _ipv6Paste, _ipv6Copy, _ipv6Exit;
        private readonly TextBox _ipv6JoinCode;
        private readonly FrameworkElement _ipv6Actions, _ipv6PreparePanel, _ipv6JoinPanel, _ipv6ReadyPanel, _ipv6MembersPanel, _ipv6JoinGuide;
        private readonly StepRow[] _ipv6HostSteps, _ipv6JoinSteps;
        private string _ipv6Signature = "";
        private bool _ipv6Probed, _ipv6JoinMode;
        private DateTime _ipv6CopiedAt = DateTime.MinValue;

        // ---- 联机与网络（从 Plus 设置页迁移） ----
        private TextBlock _networkState = null!;
        private TextBox _port = null!;

        // ---- Motion ----
        private readonly SpringMotion _arcPresence, _badgeMotion, _titleMotion, _markMotion, _flowMotion;
        private readonly ScaleTransform _flowScale = new(1, 1);
        private readonly TranslateTransform _flowShift = new();
        private TerracottaLobbyController.LobbyFlow _shownFlow;
        private double _flowTravel, _flowStartScale = 1;
        private bool _showingLobby, _flowExiting, _swappingFlow;
        private DispatcherOperation? _flowSwap;
        private double _spinSpeed, _breath;
        private TimeSpan? _lastFrame;
        private bool _busy, _hooked, _primed, _disposed;
        // 组件更新: a second page of content in the same scroller, shown instead of the lobby.
        private readonly TerracottaUpdateView _updates;
        private string? _sceneKey, _headline, _badgeKind;

        internal TerracottaLobbyView(GlassTerracottaPage owner, TerracottaLobbyController page)
        {
            _owner = owner; _page = page;
            Root = new ScrollViewer { Content = _stack, Style = owner.StyleOf("GlassPresentationScrollViewer"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            SmoothScroll.SetIsEnabled(Root, true);
            _updates = new TerracottaUpdateView(owner, page);

            // ---------- Halo ----------
            _glow.SetResourceReference(Shape.FillProperty, "GlassPresentationAccent");
            _glow.OpacityMask = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(120, 0, 0, 0), 0), new GradientStop(Color.FromArgb(44, 0, 0, 0), .55), new GradientStop(Colors.Transparent, 1) } };
            _glow.RenderTransformOrigin = new Point(.5, .5); _glow.RenderTransform = _glowScale; _glow.Opacity = .55;
            _halo.Children.Add(_glow);
            var track = new Ellipse { Width = Ring * 2, Height = Ring * 2, StrokeThickness = 3.5, Opacity = .5 };
            track.SetResourceReference(Shape.StrokeProperty, "GlassPresentationTrack");
            _halo.Children.Add(track);
            _arc.SetResourceReference(Shape.StrokeProperty, "GlassPresentationAccent");
            _arc.RenderTransformOrigin = new Point(.5, .5); _arc.RenderTransform = _arcTurn;
            _halo.Children.Add(_arc);
            _mark.SetResourceReference(Shape.StrokeProperty, "GlassPresentationText");
            _mark.RenderTransform = _markScale;
            _halo.Children.Add(_mark);
            _badgeFace.SetResourceReference(Shape.FillProperty, "GlassPresentationAccent");
            _badgeFace.SetResourceReference(Shape.StrokeProperty, "GlassPresentationFill");
            _badgeGlyph.SetResourceReference(Shape.StrokeProperty, "GlassPresentationOnAccent");
            _badge.Children.Add(_badgeFace); _badge.Children.Add(_badgeGlyph);
            _badge.RenderTransform = _badgeScale;
            _halo.Children.Add(_badge);

            // ---------- Chip, headline, detail ----------
            _chip.SetResourceReference(Border.BackgroundProperty, "GlassPresentationField");
            _chip.SetResourceReference(Border.BorderBrushProperty, "GlassPresentationEdge");
            _chipText = owner.PlainText(""); _chipText.FontSize = 12;
            _chipText.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _chip.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _chipDot, _chipText } };

            _title = owner.PlainText(""); _title.FontSize = 22; _title.FontWeight = FontWeights.SemiBold; _title.TextAlignment = TextAlignment.Center;
            _title.TextWrapping = TextWrapping.Wrap; _title.Margin = new Thickness(0, 12, 0, 0); _title.RenderTransform = _titleShift;
            _title.SetResourceReference(TextBlock.FontFamilyProperty, "GlassPresentationDisplayFont");
            _detail = owner.PlainText(""); _detail.FontSize = 13.5; _detail.TextAlignment = TextAlignment.Center; _detail.TextWrapping = TextWrapping.Wrap;
            _detail.Margin = new Thickness(24, 6, 24, 0); _detail.MaxWidth = 520; _detail.HorizontalAlignment = HorizontalAlignment.Center;
            _detail.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _error = owner.PlainText(""); _error.FontSize = 13; _error.TextAlignment = TextAlignment.Center; _error.TextWrapping = TextWrapping.Wrap;
            _error.Margin = new Thickness(24, 8, 24, 0); _error.MaxWidth = 520; _error.HorizontalAlignment = HorizontalAlignment.Center;
            _error.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationDanger");

            // ---------- Share ticket ----------
            _ticket.SetResourceReference(Border.BackgroundProperty, "GlassPresentationField");
            _ticket.SetResourceReference(Border.BorderBrushProperty, "GlassPresentationEdge");
            var ticket = new Grid();
            ticket.ColumnDefinitions.Add(new ColumnDefinition());
            ticket.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _shareLabel = owner.PlainText(""); _shareLabel.FontSize = 12;
            _shareLabel.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _shareText = owner.PlainText(""); _shareText.FontSize = 21; _shareText.FontWeight = FontWeights.SemiBold; _shareText.TextWrapping = TextWrapping.Wrap;
            _shareText.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"); _shareText.Margin = new Thickness(0, 2, 0, 0);
            var shareStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _shareLabel, _shareText } };
            ticket.Children.Add(shareStack);
            _copy = Action("复制", () => { if (_page.CopyShare()) _copiedAt = DateTime.UtcNow; });
            _copy.MinWidth = 80; _copy.Height = 36; _copy.Margin = new Thickness(16, 0, 0, 0); _copy.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_copy, 1); ticket.Children.Add(_copy);
            _ticket.Child = ticket;

            // ---------- Code field ----------
            _codeRow.ColumnDefinitions.Add(new ColumnDefinition());
            _codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _codeBox = new TextBox { Style = owner.StyleOf("GlassPresentationTextBox"), Height = 44, FontSize = 15, MaxLength = 512 };
            AutomationProperties.SetName(_codeBox, "房间码");
            var placeholder = new TextBlock { Text = "粘贴房主分享的 U/ 开头房间码", Margin = new Thickness(15, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, FontSize = 14 };
            owner.TextStyle(placeholder); placeholder.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            GlassPageResources.BindTextPlaceholder(_codeBox, placeholder);
            _codeBox.TextChanged += (_, _) =>
            {
                if (_page.Code == _codeBox.Text) return;
                _page.Code = _codeBox.Text;
                _owner.QueueRefresh();
            };
            _codeBox.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Enter || !_join.IsEnabled) return;
                args.Handled = true;
                _ = JoinRoomAsync();
            };
            var field = new Grid { Children = { _codeBox, placeholder } };
            _codeRow.Children.Add(field);
            _paste = Action("粘贴", _page.PasteCode);
            _paste.MinWidth = 80; _paste.Height = 44; _paste.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(_paste, 1); _codeRow.Children.Add(_paste);

            // ---------- Actions ----------
            _enable = Primary("下载并启用", () => _ = _page.EnableAsync());
            _create = Primary("创建房间", () => _ = CreateRoomAsync());
            _join = Primary("加入房间", () => _ = JoinRoomAsync());
            _back = Primary("返回大厅", () => _ = _page.LeaveAsync());
            _launchGuest = Primary("启动游戏", _page.LaunchGame);
            _cancel = Secondary("取消连接", () => _ = _page.LeaveAsync());
            _leave = Secondary("退出房间", () => _ = _page.LeaveAsync());
            foreach (Button action in new[] { _enable, _create, _join, _back, _launchGuest, _cancel, _leave }) _actions.Children.Add(action);

            foreach (UIElement part in new UIElement[] { _halo, _chip, _title, _detail, _error, _ticket, _codeRow, _actions }) _hero.Children.Add(part);
            _stack.Children.Add(HeroPlate(_hero));

            // ---------- Host guide ----------
            _hostSteps = new[] {
                new StepRow(owner, 1, "选择游戏实例", Action("选择实例", _page.ChooseInstance)),
                new StepRow(owner, 2, "进入存档并对局域网开放", Action("启动游戏", _page.LaunchGame)),
                new StepRow(owner, 3, "创建房间并分享房间码", null)
            };
            _hostGuide = GuidePlate("开房准备", "按顺序完成，陶瓦会自动找到你对局域网开放的世界。", _hostSteps);

            // ---------- Join guide ----------
            _joinSteps = new[] {
                new StepRow(owner, 1, "获取房间码", null),
                new StepRow(owner, 2, "粘贴并加入", null),
                new StepRow(owner, 3, "进入多人游戏", Action("启动游戏", _page.LaunchGame))
            };
            _joinGuide = GuidePlate("加入好友的房间", "支持独立陶瓦、HMCL 与 PCL CE 创建的标准 U/ 房间码。", _joinSteps);

            // ---------- Members ----------
            var members = new StackPanel();
            var membersHeader = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            membersHeader.ColumnDefinitions.Add(new ColumnDefinition());
            membersHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var membersTitle = owner.PlainText("房间成员"); membersTitle.FontSize = 16; membersTitle.FontWeight = FontWeights.SemiBold;
            _membersCount = owner.PlainText(""); _membersCount.FontSize = 12; _membersCount.VerticalAlignment = VerticalAlignment.Center;
            _membersCount.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            Grid.SetColumn(_membersCount, 1);
            membersHeader.Children.Add(membersTitle); membersHeader.Children.Add(_membersCount);
            members.Children.Add(membersHeader); members.Children.Add(_members);
            _membersPlate = SectionPlate(members);

            _stack.Children.Add(_hostGuide); _stack.Children.Add(_joinGuide); _stack.Children.Add(_membersPlate);

            // ---------- IPv6 直连（自研，复刻陶瓦状态机） ----------
            var ipv6 = new StackPanel();
            var ipv6Halo = new Grid { Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(0, 4, 0, 0) };
            var ipv6Ring = new Ellipse { Width = 84, Height = 84, StrokeThickness = 3, Opacity = .45 };
            ipv6Ring.SetResourceReference(Shape.StrokeProperty, "GlassPresentationEdge");
            var ipv6Mark = new Path { Data = NetworkGlyph, Width = 38, Height = 38, Stretch = Stretch.Uniform, StrokeThickness = 2 };
            ipv6Mark.SetResourceReference(Shape.StrokeProperty, "GlassPresentationText");
            ipv6Halo.Children.Add(ipv6Ring); ipv6Halo.Children.Add(ipv6Mark);
            _ipv6Status = owner.PlainText(""); _ipv6Status.FontSize = 12; _ipv6Status.TextAlignment = TextAlignment.Center; _ipv6Status.Margin = new Thickness(0, 10, 0, 0);
            _ipv6Status.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _ipv6Title = owner.PlainText("IPv6 直连联机"); _ipv6Title.FontSize = 22; _ipv6Title.FontWeight = FontWeights.SemiBold; _ipv6Title.TextAlignment = TextAlignment.Center; _ipv6Title.TextWrapping = TextWrapping.Wrap; _ipv6Title.Margin = new Thickness(0, 12, 0, 0);
            _ipv6Title.SetResourceReference(TextBlock.FontFamilyProperty, "GlassPresentationDisplayFont");
            _ipv6Detail = owner.PlainText("依托公网 IPv6 直连，无需中转服务器；无公网 IPv6 时该方案不可用。");
            _ipv6Detail.FontSize = 13.5; _ipv6Detail.TextAlignment = TextAlignment.Center; _ipv6Detail.TextWrapping = TextWrapping.Wrap;
            _ipv6Detail.Margin = new Thickness(24, 6, 24, 0); _ipv6Detail.MaxWidth = 520; _ipv6Detail.HorizontalAlignment = HorizontalAlignment.Center;
            _ipv6Detail.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _ipv6Hint = owner.PlainText(""); _ipv6Hint.FontSize = 12; _ipv6Hint.TextAlignment = TextAlignment.Center; _ipv6Hint.TextWrapping = TextWrapping.Wrap;
            _ipv6Hint.Margin = new Thickness(24, 8, 24, 0); _ipv6Hint.MaxWidth = 520; _ipv6Hint.HorizontalAlignment = HorizontalAlignment.Center;
            _ipv6Hint.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");

            _ipv6HostSteps = new[]
            {
                new StepRow(_owner, 1, "选择游戏实例", Action("选择实例", _page.ChooseInstance)),
                new StepRow(_owner, 2, "进入存档并对局域网开放", Action("启动游戏", _page.LaunchGame)),
                new StepRow(_owner, 3, "创建房间并分享回执码", null)
            };
            _ipv6PreparePanel = GuidePlate("开房准备", "按顺序完成，IPv6 直连会在本机监听；如系统防火墙弹窗请选择允许。", _ipv6HostSteps);
            _ipv6JoinSteps = new[]
            {
                new StepRow(_owner, 1, "获取回执码", null),
                new StepRow(_owner, 2, "粘贴并加入", null),
                new StepRow(_owner, 3, "进入多人游戏", Action("启动游戏", _page.LaunchGame))
            };
            _ipv6JoinGuide = GuidePlate("加入好友的房间", "粘贴房主发来的 D- 回执码，连接成功后从多人游戏进入。", _ipv6JoinSteps);

            _ipv6JoinCode = new TextBox { Style = owner.StyleOf("GlassPresentationTextBox"), Height = 44, FontSize = 14, MaxLength = 256 };
            AutomationProperties.SetName(_ipv6JoinCode, "IPv6 回执码");
            var joinPlaceholder = new TextBlock { Text = "粘贴房主分享的 D- 回执码", Margin = new Thickness(15, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, FontSize = 14 };
            owner.TextStyle(joinPlaceholder); joinPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            GlassPageResources.BindTextPlaceholder(_ipv6JoinCode, joinPlaceholder);
            _ipv6JoinCode.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Enter) return;
                args.Handled = true;
                _ = JoinIpv6FromPanelAsync();
            };
            _ipv6Paste = Action("粘贴", PasteIpv6Code); _ipv6Paste.MinWidth = 80; _ipv6Paste.Height = 44; _ipv6Paste.Margin = new Thickness(8, 0, 0, 0);
            var joinField = new Grid { Children = { _ipv6JoinCode, joinPlaceholder } };
            var joinRow = new Grid { Margin = new Thickness(24, 12, 24, 0), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center };
            joinRow.ColumnDefinitions.Add(new ColumnDefinition()); joinRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            joinRow.Children.Add(joinField); Grid.SetColumn(_ipv6Paste, 1); joinRow.Children.Add(_ipv6Paste);
            _ipv6JoinError = owner.PlainText(""); _ipv6JoinError.FontSize = 12.5; _ipv6JoinError.TextAlignment = TextAlignment.Center; _ipv6JoinError.TextWrapping = TextWrapping.Wrap;
            _ipv6JoinError.Margin = new Thickness(24, 8, 24, 0); _ipv6JoinError.MaxWidth = 520; _ipv6JoinError.HorizontalAlignment = HorizontalAlignment.Center; _ipv6JoinError.Visibility = Visibility.Collapsed;
            _ipv6JoinError.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationDanger");
            _ipv6JoinButton = Primary("加入房间", () => _ = JoinIpv6FromPanelAsync());
            _ipv6JoinButton.HorizontalAlignment = HorizontalAlignment.Center; _ipv6JoinButton.Margin = new Thickness(0, 14, 0, 0);
            var joinPanel = new StackPanel();
            joinPanel.Children.Add(_ipv6JoinGuide); joinPanel.Children.Add(joinRow); joinPanel.Children.Add(_ipv6JoinError); joinPanel.Children.Add(_ipv6JoinButton);
            _ipv6JoinPanel = joinPanel;

            _ipv6ReadyCode = owner.PlainText(""); _ipv6ReadyCode.FontSize = 15; _ipv6ReadyCode.TextWrapping = TextWrapping.Wrap;
            _ipv6ReadyCode.FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");
            _ipv6Copy = Action("复制", CopyIpv6Code); _ipv6Copy.MinWidth = 80; _ipv6Copy.Height = 36; _ipv6Copy.Margin = new Thickness(12, 0, 0, 0); _ipv6Copy.VerticalAlignment = VerticalAlignment.Center;
            var readyCodeRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            readyCodeRow.ColumnDefinitions.Add(new ColumnDefinition()); readyCodeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            readyCodeRow.Children.Add(_ipv6ReadyCode); Grid.SetColumn(_ipv6Copy, 1); readyCodeRow.Children.Add(_ipv6Copy);
            var readyTitle = owner.PlainText("房间已就绪"); readyTitle.FontSize = 16; readyTitle.FontWeight = FontWeights.SemiBold;
            _ipv6Exit = Secondary("退出房间", ExitIpv6Room); _ipv6Exit.HorizontalAlignment = HorizontalAlignment.Center; _ipv6Exit.Margin = new Thickness(0, 14, 0, 0);
            var readyStack = new StackPanel { Children = { readyTitle, readyCodeRow, _ipv6Exit } };
            _ipv6ReadyPanel = SectionPlate(readyStack);

            _ipv6MembersCount = owner.PlainText(""); _ipv6MembersCount.FontSize = 12.5;
            _ipv6MembersCount.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            var ipv6MembersTitle = owner.PlainText("房间成员"); ipv6MembersTitle.FontSize = 16; ipv6MembersTitle.FontWeight = FontWeights.SemiBold;
            _ipv6MembersCount.Margin = new Thickness(0, 6, 0, 0);
            var membersPanel = new StackPanel { Children = { ipv6MembersTitle, _ipv6MembersCount } };
            _ipv6MembersPanel = SectionPlate(membersPanel);
            _ipv6MembersPanel.Visibility = Visibility.Collapsed;

            _ipv6Actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
            _ipv6Toggle = Primary("创建房间", () => _ = StartIpv6FromChoiceAsync());
            _ipv6Refresh = Action("重新检测", () =>
            {
                if (PlusKernel.Current.Initialized) PlusKernel.Current.Ipv6.RefreshAvailability();
                _owner.Refresh();
            });
            ((StackPanel)_ipv6Actions).Children.Add(_ipv6Toggle); ((StackPanel)_ipv6Actions).Children.Add(_ipv6Refresh);
            var ipv6Note = owner.PlainText("自研方案 · 与陶瓦联机共用同一入口，同一时间仅能运行一种联机方式。");
            ipv6Note.FontSize = 11.5; ipv6Note.TextAlignment = TextAlignment.Center; ipv6Note.TextWrapping = TextWrapping.Wrap;
            ipv6Note.Margin = new Thickness(24, 10, 24, 0); ipv6Note.MaxWidth = 520; ipv6Note.HorizontalAlignment = HorizontalAlignment.Center;
            ipv6Note.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            ipv6.Children.Add(ipv6Halo); ipv6.Children.Add(_ipv6Status); ipv6.Children.Add(_ipv6Title);
            ipv6.Children.Add(_ipv6Detail); ipv6.Children.Add(_ipv6Hint); ipv6.Children.Add(_ipv6Actions);
            ipv6.Children.Add(_ipv6PreparePanel); ipv6.Children.Add(_ipv6JoinPanel); ipv6.Children.Add(_ipv6ReadyPanel); ipv6.Children.Add(_ipv6MembersPanel); ipv6.Children.Add(ipv6Note);
            _ipv6JoinPanel.Visibility = Visibility.Collapsed; _ipv6ReadyPanel.Visibility = Visibility.Collapsed;
            _ipv6Plate = HeroPlate(ipv6);
            _stack.Children.Add(_ipv6Plate);

            // ---------- 联机与网络（自 Plus 设置页迁移） ----------
            BuildNetworkSettings();

            // ---------- Footer ----------
            var attribution = owner.PlainText(TerracottaLobbyController.Attribution); attribution.FontSize = 12; attribution.HorizontalAlignment = HorizontalAlignment.Center;
            attribution.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            _uninstall = Link("卸载组件", () => _ = _page.RequestUninstallAsync());
            _uninstallDot = Dot();
            var links = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
                Children = { Link("联机帮助", TerracottaLobbyController.OpenHelp), Dot(), Link("项目与许可", TerracottaLobbyController.OpenLicense), _uninstallDot, _uninstall } };
            _stack.Children.Add(new StackPanel { Margin = new Thickness(0, 6, 0, 0), Children = { attribution, links } });

            // ---------- Motion ----------
            bool snap() => !MotionPreferences.AllowsAnimation;
            _arcPresence = new SpringMotion(_arc, 0, value => { _arc.Opacity = Math.Clamp(value, 0, 1); UpdateFrames(); }, new SpringParameters(.4, 1));
            _badgeMotion = new SpringMotion(_badge, 0, value => _badgeScale.ScaleX = _badgeScale.ScaleY = Math.Max(0, value), new SpringParameters(.46, .52));
            _titleMotion = new SpringMotion(_title, 1, value =>
            {
                _title.Opacity = Math.Clamp(value, 0, 1);
                _titleShift.Y = 14 * (1 - value);
            }, new SpringParameters(.48, .74));
            _markMotion = new SpringMotion(_mark, 1, value => _markScale.ScaleX = _markScale.ScaleY = value, new SpringParameters(.6, .62));
            _stack.RenderTransformOrigin = new Point(.5, .42);
            _stack.RenderTransform = new TransformGroup { Children = { _flowScale, _flowShift } };
            _flowMotion = new SpringMotion(_stack, 1, ApplyFlowPose, GlassLauncherView.PageSpring) { MaxFrameSeconds = GlassLauncherView.TransitionFrameCap };

            _page.Changed += OnPageChanged;
            if (PlusKernel.Current.Initialized) PlusKernel.Current.Ipv6.Changed += OnIpv6Changed;
            Root.Loaded += (_, _) =>
            {
                if (_primed) return;
                _primed = true;
                _markMotion.Snap(.6); _markMotion.Retarget(1, snap());
                StaggeredEntrance.Play(_stack.Children.Cast<UIElement>().Concat(_hero.Children.Cast<UIElement>().Skip(1)));
                UpdateFrames();
            };
            Root.IsVisibleChanged += (_, _) => UpdateFrames();
        }

        private void OnPageChanged()
        {
            if (!_disposed) _owner.QueueRefresh();
        }

        /// <summary>把“联机与网络”从 Plus 设置页迁到联机主页，复用原生设置行与卡片。</summary>
        private void BuildNetworkSettings()
        {
            GlassSettingRowStack network = GlassSettingRows.Group(_stack, "联机与网络");
            _networkState = _owner.PlainText("");
            _networkState.FontSize = 13;
            _networkState.TextWrapping = TextWrapping.Wrap;
            _networkState.MaxWidth = 300;
            _networkState.VerticalAlignment = VerticalAlignment.Center;
            _networkState.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            Button probe = Action("重新检测", () =>
            {
                if (PlusKernel.Current.Initialized) PlusKernel.Current.Ipv6.RefreshAvailability();
                _owner.Refresh();
            });
            probe.VerticalAlignment = VerticalAlignment.Center;
            probe.Margin = new Thickness(8, 0, 0, 0);
            GlassSettingRows.Row(network, "公网 IPv6", "IPv6 直连联机依赖公网 IPv6；没有公网地址时该方案不可用。",
                new StackPanel { Orientation = Orientation.Horizontal, Children = { _networkState, probe } });

            _port = new TextBox { Style = _owner.StyleOf("GlassPresentationTextBox"), Width = 86, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(_port, "IPv6 直连端口");
            Button save = Action("应用", SavePort);
            save.VerticalAlignment = VerticalAlignment.Center;
            save.Margin = new Thickness(8, 0, 0, 0);
            GlassSettingRows.Row(network, "IPv6 直连端口", "主机监听端口；对方连接时需要填写同一个端口。",
                new StackPanel { Orientation = Orientation.Horizontal, Children = { _port, save } });
        }

        private void SavePort()
        {
            if (!int.TryParse(_port.Text.Trim(), out int value) || value is < 1024 or > 65535)
            {
                ModMain.Hint("端口需为 1024 到 65535 之间的整数。", ModMain.HintType.Red);
                _owner.Refresh();
                return;
            }
            PlusKernel.Current.Settings.SetInt(PlusSettingKeys.Ipv6Port, value);
            ModMain.Hint($"IPv6 直连端口已设为 {value}。", ModMain.HintType.Green);
            _owner.Refresh();
        }

        private void OnIpv6Changed()
        {
            if (!_disposed) _owner.QueueRefresh();
        }

        /// <summary>把 IPv6 直连状态同步到卡片，并与陶瓦联机做互斥。</summary>
        private void UpdateIpv6(TerracottaLobbyController.LobbyStage stage, bool idle)
        {
            PlusKernel kernel = PlusKernel.Current;
            bool ready = kernel.Initialized;
            if (ready && !_ipv6Probed)
            {
                _ipv6Probed = true;
                kernel.Ipv6.RefreshAvailability();
            }
            PlusLinkCoordinator? link = ready ? kernel.PlusLink : null;
            bool host = link is { Role: PlusLinkRole.Host };
            bool guest = link is { Role: PlusLinkRole.Guest };
            bool inRoom = host || guest;
            bool terracottaBusy = stage != TerracottaLobbyController.LobbyStage.Lobby;
            if (!terracottaBusy && ready && kernel.Gate.Owner == "陶瓦联机") kernel.ReleaseTerracotta();
            if (_networkState is not null)
            {
                _networkState.Text = ready ? kernel.Ipv6.Availability.Detail : "尚未检测网络。";
                if (!_port.IsKeyboardFocusWithin)
                    _port.Text = ready ? kernel.Settings.GetInt(PlusSettingKeys.Ipv6Port, 25566).ToString() : "25566";
            }

            _ipv6PreparePanel.Visibility = !inRoom && !_ipv6JoinMode ? Visibility.Visible : Visibility.Collapsed;
            _ipv6JoinPanel.Visibility = !inRoom && _ipv6JoinMode ? Visibility.Visible : Visibility.Collapsed;
            _ipv6ReadyPanel.Visibility = inRoom ? Visibility.Visible : Visibility.Collapsed;
            _ipv6MembersPanel.Visibility = host ? Visibility.Visible : Visibility.Collapsed;
            _ipv6Actions.Visibility = inRoom ? Visibility.Collapsed : Visibility.Visible;
            _ipv6JoinButton.IsEnabled = ready;

            string signature = ready
                ? $"{link?.Role}|{link?.PeerCount}|{_ipv6JoinMode}|{kernel.Ipv6.Availability.Available}|{kernel.Ipv6.Availability.Detail}"
                : "off";
            if (_ipv6Signature != signature)
            {
                _ipv6Signature = signature;
                if (host)
                {
                    _ipv6Status.Text = "房间已就绪";
                    _ipv6Title.Text = "房间已就绪";
                    _ipv6Detail.Text = "把回执码发给好友，对方在 IPv6 直连中加入即可进入你的世界。";
                    _ipv6Hint.Text = $"正在监听，已连接 {link!.PeerCount} 人。";
                    _ipv6ReadyCode.Text = link.DisplayCode;
                    _ipv6MembersCount.Text = $"房主 · 已连接 {link.PeerCount + 1} 人";
                }
                else if (guest)
                {
                    _ipv6Status.Text = "已加入房间";
                    _ipv6Title.Text = "已加入房间";
                    _ipv6Detail.Text = $"已连接房主，进入多人游戏后连接 127.0.0.1:{link!.ProxyPort}。";
                    _ipv6Hint.Text = "";
                    _ipv6ReadyCode.Text = "";
                    _ipv6MembersCount.Text = "房客 · 已连接";
                }
                else
                {
                    _ipv6Status.Text = !ready ? "内核未就绪" : kernel.Ipv6.Availability.Available ? "可用" : "不可用";
                    _ipv6Title.Text = "IPv6 直连联机";
                    _ipv6Detail.Text = "依托公网 IPv6 直连，无需中转服务器；无公网 IPv6 时该方案不可用。";
                    _ipv6Hint.Text = !ready ? "PCL_Plus 业务内核尚未就绪，IPv6 直连暂不可用。"
                        : kernel.Ipv6.Availability.Detail;
                    _ipv6ReadyCode.Text = "";
                }
            }
            _ipv6Copy.Visibility = host ? Visibility.Visible : Visibility.Collapsed;
            _ipv6Copy.Content = (DateTime.UtcNow - _ipv6CopiedAt).TotalSeconds < 2 ? "已复制" : "复制";

            _ipv6Toggle.Content = "创建房间";
            _ipv6Toggle.IsEnabled = ready && !inRoom && idle && !terracottaBusy && kernel.Ipv6.Availability.Available;
            _ipv6Toggle.ToolTip = !ready ? "业务内核尚未就绪。"
                : terracottaBusy ? "陶瓦联机正在运行，请先退出房间。"
                : !kernel.Ipv6.Availability.Available ? "当前网络没有可用的公网 IPv6 地址。"
                : "";
            if (inRoom)
            {
                _enable.IsEnabled = _create.IsEnabled = _join.IsEnabled = false;
                _enable.ToolTip = _create.ToolTip = _join.ToolTip = "IPv6 直连正在运行，请先退出房间后再使用陶瓦联机。";
            }
        }

        internal void ShowIpv6Prepare()
        {
            _ipv6JoinMode = false;
            _owner.Refresh();
        }

        internal void ShowIpv6Join()
        {
            _ipv6JoinMode = true;
            _ipv6JoinError.Visibility = Visibility.Collapsed;
            _owner.Refresh();
            _owner.Dispatcher.BeginInvoke(new Action(() => _ipv6JoinCode.Focus()));
        }

        private void PasteIpv6Code()
        {
            try
            {
                string text = Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(text)) _ipv6JoinCode.Text = text.Trim();
            }
            catch (Exception ex)
            {
                _ipv6JoinError.Text = "粘贴失败，请手动输入回执码。";
                _ipv6JoinError.Visibility = Visibility.Visible;
                PlusLog.Warning("联机", "读取剪贴板失败：" + ex.Message);
            }
        }

        private void CopyIpv6Code()
        {
            PlusLinkCoordinator? link = PlusKernel.Current.Initialized ? PlusKernel.Current.PlusLink : null;
            if (link is not { Role: PlusLinkRole.Host }) return;
            try
            {
                Clipboard.SetText(link.DisplayCode);
                _ipv6CopiedAt = DateTime.UtcNow;
                _ipv6Copy.Content = "已复制";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += (_, _) => { timer.Stop(); _owner.QueueRefresh(); };
                timer.Start();
            }
            catch (Exception ex)
            {
                ModMain.Hint("复制回执码失败，请手动选择复制。", ModMain.HintType.Red);
                PlusLog.Warning("联机", "复制回执码失败：" + ex.Message);
            }
        }

        private void ExitIpv6Room()
        {
            PlusKernel.Current.StopPlusLink();
            _ipv6JoinMode = false;
            _ipv6JoinCode.Text = "";
            _ipv6JoinError.Visibility = Visibility.Collapsed;
            _owner.Refresh();
            _owner._requestSidebarRefresh();
        }

        private async Task JoinIpv6FromPanelAsync()
        {
            PlusKernel kernel = PlusKernel.Current;
            if (!kernel.Initialized)
            {
                _ipv6JoinError.Text = "PCL_Plus 业务内核尚未就绪。";
                _ipv6JoinError.Visibility = Visibility.Visible;
                return;
            }
            string input = _ipv6JoinCode.Text.Trim();
            if (string.IsNullOrWhiteSpace(input))
            {
                _ipv6JoinError.Text = "请输入房主分享的 D- 回执码。";
                _ipv6JoinError.Visibility = Visibility.Visible;
                return;
            }
            if (!InviteCodeCodec.TryDecode(PlusLinkCoordinator.NormalizeDisplayCode(input), out _, out _))
            {
                _ipv6JoinError.Text = "回执码格式不正确，请检查后重试。";
                _ipv6JoinError.Visibility = Visibility.Visible;
                return;
            }
            _ipv6JoinError.Visibility = Visibility.Collapsed;
            _ipv6JoinButton.IsEnabled = false;
            if (!kernel.JoinPlusLink(input, out string message))
            {
                _ipv6JoinError.Text = message;
                _ipv6JoinError.Visibility = Visibility.Visible;
                _ipv6JoinButton.IsEnabled = true;
                return;
            }
            if (!await WaitConnectedAsync(12000).ConfigureAwait(true))
            {
                kernel.StopPlusLink();
                _ipv6JoinError.Text = "连接超时，请确认房主仍在房间且回执码未过期。";
                _ipv6JoinError.Visibility = Visibility.Visible;
                _ipv6JoinButton.IsEnabled = true;
                return;
            }
            _owner.Refresh();
            _owner._requestSidebarRefresh();
        }

        private async Task ToggleIpv6Async()
        {
            PlusKernel kernel = PlusKernel.Current;
            if (!kernel.Initialized)
            {
                ModMain.Hint("PCL_Plus 业务内核尚未就绪。");
                return;
            }
            try
            {
                if (kernel.Ipv6.State == MultiplayerState.Running)
                {
                    await kernel.StopIpv6Async();
                    ModMain.Hint("IPv6 直连已停止。");
                    _owner._requestSidebarRefresh();
                }
                else
                {
                    string endpoint = await kernel.StartIpv6Async();
                    ModMain.Hint("IPv6 直连已启动：" + endpoint);
                }
            }
            catch (Exception ex)
            {
                ModMain.Hint(ex.Message);
            }
            _owner.Refresh();
        }

        internal Task StartIpv6FromChoiceAsync()
        {
            PlusKernel kernel = PlusKernel.Current;
            if (!kernel.Initialized)
            {
                ModMain.Hint("PCL_Plus 业务内核尚未就绪。");
                return Task.CompletedTask;
            }
            if (kernel.PlusLink.Role != PlusLinkRole.None)
            {
                if (ModMain.MyMsgBox(
                        "IPv6 直连房间已经在运行。重新创建会生成新的回执码并断开当前连接，是否继续？",
                        "IPv6 直连 · 重新创建", "重新创建", "取消", IsWarn: true) != 1)
                    return Task.CompletedTask;
                kernel.StopPlusLink();
            }

            if (!kernel.StartPlusLinkHost(25565, out string message))
            {
                ModMain.MyMsgBox(message, "IPv6 直连 · 创建失败", "确定", IsWarn: true);
                _owner.Refresh();
                return Task.CompletedTask;
            }

            string code = kernel.PlusLink.DisplayCode ?? "";
            _owner._requestSidebarRefresh();
            bool copied = false;
            try
            {
                Clipboard.SetText(code);
                copied = true;
            }
            catch (Exception ex)
            {
                PlusLog.Warning("联机", "复制 IPv6 回执码失败：" + ex.Message);
            }

            ModMain.MyMsgBox(
                "房间已创建。把下面的回执码发给好友，好友加入后会直接建立直连。\n\n" + code +
                (copied ? "\n\n回执码已复制到剪贴板。" : "\n\n剪贴板不可用，请手动复制上面的回执码。"),
                "IPv6 直连 · 创建房间", "好");
            _owner.Refresh();
            return Task.CompletedTask;
        }

        internal async Task JoinPlusLinkAsync()
        {
            PlusKernel kernel = PlusKernel.Current;
            if (!kernel.Initialized)
            {
                ModMain.Hint("PCL_Plus 业务内核尚未就绪。");
                return;
            }
            if (kernel.PlusLink.Role != PlusLinkRole.None)
            {
                ModMain.Hint("IPv6 直连已经在运行，请先停止当前房间。");
                return;
            }

            string lastCode = "";
            while (!_disposed)
            {
                string entered = ModMain.MyMsgBoxInput(
                    "加入 IPv6 直连房间",
                    "填写房主发来的 D- 回执码。",
                    lastCode,
                    new Collection<Validate>
                    {
                        new ValidateNullOrWhiteSpace(),
                        new ValidateFunc(value => InviteCodeCodec.TryDecode(
                            PlusLinkCoordinator.NormalizeDisplayCode(value?.Trim()), out _, out _)
                            ? "" : "回执码格式不正确，请检查后重试。")
                    },
                    "回执码形如 D-XXXX-…",
                    "加入", "取消");
                if (string.IsNullOrWhiteSpace(entered)) return;
                lastCode = entered.Trim();

                if (!kernel.JoinPlusLink(lastCode, out string message))
                {
                    ModMain.Hint(message);
                    continue;
                }

                if (await WaitConnectedAsync(12000).ConfigureAwait(true))
                {
                    ModMain.MyMsgBox(
                        "已连接房主。进入游戏的多人游戏后，直接连接 127.0.0.1:" + kernel.PlusLink.ProxyPort + "。",
                        "IPv6 直连 · 已连接", "好");
                    _owner.Refresh();
                    return;
                }

                kernel.StopPlusLink();
                ModMain.Hint("连接超时，请确认房主的回执码仍然有效后重试。");
            }
        }

        private static async Task<bool> WaitConnectedAsync(int timeoutMs)
        {
            for (int waited = 0; waited < timeoutMs; waited += 250)
            {
                if (PlusKernel.Current.PlusLink.IsConnected) return true;
                await Task.Delay(250).ConfigureAwait(true);
            }
            return PlusKernel.Current.PlusLink.IsConnected;
        }

        private bool EnterTerracotta()
        {
            if (!PlusKernel.Current.Initialized)
            {
                ModMain.Hint("PCL_Plus 业务内核尚未就绪。");
                return false;
            }
            if (!PlusKernel.Current.TryAcquireTerracotta(out string message))
            {
                ModMain.Hint(message);
                return false;
            }
            return true;
        }

        private async Task CreateRoomAsync()
        {
            if (!EnterTerracotta()) return;
            try { await _page.CreateAsync(); }
            catch (Exception ex) { ModMain.Hint("创建房间失败：" + ex.Message); }
            _owner.Refresh();
        }

        private async Task JoinRoomAsync()
        {
            if (!EnterTerracotta()) return;
            try { await _page.JoinAsync(); }
            catch (Exception ex) { ModMain.Hint("加入房间失败：" + ex.Message); }
            _owner.Refresh();
        }

        // ---------- Reading the controller ----------

        internal void Pull()
        {
            if (_disposed) return;
            bool updates = _page.Section == TerracottaLobbyController.LobbySection.Updates;
            ShowSection(updates ? _updates.Content : _stack);
            if (updates)
            {
                _updates.Pull();
                return;
            }
            TerracottaLobbyController.LobbyStage stage = _page.Stage;
            bool lobby = stage == TerracottaLobbyController.LobbyStage.Lobby;
            if (!PrepareFlow(lobby)) return;
            TerracottaLobbyController.LobbyFlow flow = _shownFlow;
            bool idle = _page.IsIdle, host = _page.IsHost;
            string? activity = _page.ActivityLabel, error = _page.ErrorText, share = _page.ShareValue;
            bool room = stage == TerracottaLobbyController.LobbyStage.Room;
            bool joinFlow = lobby && flow == TerracottaLobbyController.LobbyFlow.Join, createFlow = lobby && flow == TerracottaLobbyController.LobbyFlow.Create;
            bool connecting = stage == TerracottaLobbyController.LobbyStage.Connecting;
            bool cached = _page.ComponentCached;
            int players = _page.Players.Count;

            // Headline and detail.
            string headline = activity is not null && stage is TerracottaLobbyController.LobbyStage.Setup ? "正在准备陶瓦联机" : stage switch
            {
                TerracottaLobbyController.LobbyStage.Setup => "和好友一起联机",
                TerracottaLobbyController.LobbyStage.Lobby => joinFlow ? "加入好友的世界" : "邀请好友来你的世界",
                TerracottaLobbyController.LobbyStage.Connecting => host ? "正在开设房间" : "正在连接房主",
                TerracottaLobbyController.LobbyStage.Room => host ? "房间已就绪" : "已加入房间",
                _ => "联机已中断"
            };
            string detail = activity ?? (lobby
                ? joinFlow ? "粘贴房主分享的房间码，即可加入对方的世界。" : "在游戏中对局域网开放存档后创建房间，再把房间码发给好友。"
                : _page.StatusText);
            SetHeadline(headline, stage == TerracottaLobbyController.LobbyStage.Failed);
            _detail.Text = detail;
            _error.Text = error ?? "";
            _error.Visibility = Visible(!string.IsNullOrEmpty(error));

            // Status chip.
            _chip.Visibility = Visible(stage != TerracottaLobbyController.LobbyStage.Setup);
            _chipText.Text = stage switch
            {
                TerracottaLobbyController.LobbyStage.Lobby => "陶瓦联机已就绪",
                TerracottaLobbyController.LobbyStage.Connecting => "连接中",
                TerracottaLobbyController.LobbyStage.Room => players > 0 ? $"在线 · {players} 人" : "在线",
                _ => "已中断"
            };
            _chipDot.SetResourceReference(Shape.FillProperty, stage == TerracottaLobbyController.LobbyStage.Failed ? "GlassPresentationDanger" :
                connecting ? "GlassPresentationSecondary" : "GlassPresentationAccent");

            // Halo: orbit while the helper works, badge for the outcome.
            SetBusy(activity is not null || connecting);
            SetBadge(room ? "check" : stage == TerracottaLobbyController.LobbyStage.Failed || !string.IsNullOrEmpty(error) ? "alert" : null);

            // Share ticket.
            _ticket.Visibility = Visible(room && share is not null);
            _shareLabel.Text = host ? "房间码" : "直连地址";
            _shareText.Text = share ?? "";
            _copy.Content = DateTime.UtcNow - _copiedAt < TimeSpan.FromSeconds(1.6) ? "已复制" : "复制";
            _copy.IsEnabled = idle && share is not null;

            // Code field.
            _codeRow.Visibility = Visible(joinFlow);
            if (_codeBox.Text != _page.Code) { _codeBox.Text = _page.Code; _codeBox.CaretIndex = _codeBox.Text.Length; }
            _codeBox.IsEnabled = _paste.IsEnabled = joinFlow && idle;

            // Actions.
            _enable.Visibility = Visible(stage == TerracottaLobbyController.LobbyStage.Setup);
            _enable.Content = cached ? "启用陶瓦联机" : "下载并启用";
            _enable.IsEnabled = idle;
            _create.Visibility = Visible(createFlow);
            _create.IsEnabled = idle;
            _join.Visibility = Visible(joinFlow);
            _join.IsEnabled = idle && !string.IsNullOrWhiteSpace(_page.Code);
            _cancel.Visibility = Visible(connecting);
            _cancel.IsEnabled = idle;
            _back.Visibility = Visible(stage == TerracottaLobbyController.LobbyStage.Failed);
            _back.IsEnabled = idle;
            _launchGuest.Visibility = Visible(room && !host && !_page.GameRunning);
            _launchGuest.IsEnabled = idle && _page.CanLaunch;
            _leave.Visibility = Visible(room);
            _leave.IsEnabled = idle;
            _actions.Visibility = Visible(_actions.Children.Cast<UIElement>().Any(action => action.Visibility == Visibility.Visible));

            // Guides.
            bool hostGuide = createFlow || connecting && host;
            _hostGuide.Visibility = Visible(hostGuide);
            if (hostGuide) UpdateHostSteps(idle, connecting);
            bool joinGuide = joinFlow || connecting && !host;
            _joinGuide.Visibility = Visible(joinGuide);
            if (joinGuide) UpdateJoinSteps(idle, connecting);
            _membersPlate.Visibility = Visible(room && players > 0);
            if (room) UpdateMembers();
            UpdateIpv6(stage, idle);

            // Footer.
            _uninstall.Visibility = _uninstallDot.Visibility = Visible(cached);
            _uninstall.IsEnabled = idle;

            // A new scene enters like a fresh page: the hero contents and the plates below rise in turn.
            string scene = $"{stage}:{(lobby ? flow : default)}:{host}";
            if (_sceneKey != scene)
            {
                bool first = _sceneKey is null;
                _sceneKey = scene;
                if (!first && _primed && !_swappingFlow)
                    StaggeredEntrance.Play(_hero.Children.Cast<UIElement>().Skip(1).Concat(_stack.Children.Cast<UIElement>().Skip(1)));
            }
        }

        // Swaps the scroller between the lobby and the component page; the incoming page starts at the top and rises in.
        private void ShowSection(StackPanel content)
        {
            if (ReferenceEquals(Root.Content, content)) return;
            Root.Content = content;
            Root.ScrollToTop();
            if (_primed) StaggeredEntrance.Play(content.Children.Cast<UIElement>());
        }

        private bool CanAnimateFlow => _primed && Root.IsVisible && _owner.Live(Root) && MotionPreferences.AllowsAnimation &&
            Window.GetWindow(Root) is FormMain { GlassView.AnimateInnerPageChanges: true };

        private bool PrepareFlow(bool lobby)
        {
            bool samePageStage = _showingLobby && lobby;
            _showingLobby = lobby;
            if (!samePageStage || !CanAnimateFlow)
            {
                _shownFlow = _page.Flow;
                if (_flowExiting || _flowMotion.IsRunning)
                {
                    CancelFlowExit();
                    _flowMotion.Snap(1);
                }
                return true;
            }
            if (_shownFlow == _page.Flow)
            {
                if (_flowExiting)
                {
                    CancelFlowExit();
                    _flowMotion.Retarget(1);
                }
                return true;
            }
            if (!_flowExiting)
            {
                if (_flowMotion.Value >= .999)
                {
                    _flowTravel = -Direction(_page.Flow) * GlassLauncherView.PageExitTravel;
                    _flowStartScale = GlassLauncherView.PageExitScale;
                }
                _flowExiting = true;
                _stack.IsHitTestVisible = false;
                if (_stack.IsKeyboardFocusWithin) Keyboard.ClearFocus();
                _flowMotion.Retarget(0);
            }
            return false;
        }

        private static int Direction(TerracottaLobbyController.LobbyFlow flow) => flow == TerracottaLobbyController.LobbyFlow.Join ? 1 : -1;

        private void ApplyFlowPose(double value)
        {
            double p = Math.Clamp(value, 0, 1);
            _stack.Opacity = p * p * (3 - 2 * p);
            _flowScale.ScaleX = _flowScale.ScaleY = _flowStartScale + (1 - _flowStartScale) * p;
            _flowShift.Y = _flowTravel * (1 - p);
            if (_flowExiting && p <= MotionTokens.VisibilityThreshold && _flowSwap is null)
                _flowSwap = Root.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(FinishFlowExit));
        }

        private void CancelFlowExit()
        {
            _flowSwap?.Abort();
            _flowSwap = null;
            _flowExiting = false;
            _stack.IsHitTestVisible = true;
        }

        private void FinishFlowExit()
        {
            _flowSwap = null;
            if (_disposed || !_flowExiting) return;
            CancelFlowExit();
            bool animate = CanAnimateFlow && _page.Stage == TerracottaLobbyController.LobbyStage.Lobby && _shownFlow != _page.Flow;
            if (!animate)
            {
                _owner.Refresh();
                if (!_disposed) _flowMotion.Retarget(1, !CanAnimateFlow);
                return;
            }
            _shownFlow = _page.Flow;
            _flowTravel = Direction(_shownFlow) * GlassLauncherView.PageRise;
            _flowStartScale = MotionTokens.RevealScale;
            _flowMotion.Snap(0);
            _swappingFlow = true;
            try { _owner.Refresh(); }
            finally { _swappingFlow = false; }
            if (!_disposed) _flowMotion.Retarget(1, !CanAnimateFlow);
        }

        private void UpdateHostSteps(bool idle, bool scanning)
        {
            string? instance = _page.InstanceName;
            bool running = _page.GameRunning, chosen = instance is not null;
            int current = scanning ? 3 : !chosen ? 1 : !running ? 2 : 3;
            _hostSteps[0].Show(chosen ? StepState.Done : StepState.Current, chosen ? "当前实例 · " + instance : "尚未选择游戏实例", true,
                idle && _page.CanChooseInstance);
            _hostSteps[1].Show(running ? StepState.Done : current == 2 ? StepState.Current : StepState.Pending,
                running ? "游戏运行中 · 进入存档后按 Esc，选择「对局域网开放」" : "启动游戏，进入存档后按 Esc，选择「对局域网开放」",
                !running, idle && _page.CanLaunch);
            _hostSteps[2].Show(current == 3 ? StepState.Current : StepState.Pending,
                scanning ? _page.StatusText : "点击上方“创建房间”，陶瓦会生成房间码", false, false);
        }

        private void UpdateJoinSteps(bool idle, bool connecting)
        {
            bool hasCode = !string.IsNullOrWhiteSpace(_page.Code), running = _page.GameRunning;
            _joinSteps[0].Show(hasCode || connecting ? StepState.Done : StepState.Current, "向房主索要以 U/ 开头的房间码", false, false);
            _joinSteps[1].Show(connecting ? StepState.Current : hasCode ? StepState.Current : StepState.Pending,
                connecting ? _page.StatusText : "粘贴到上方输入框，点击“加入房间”", false, false);
            _joinSteps[2].Show(running ? StepState.Done : StepState.Pending,
                running ? "游戏运行中 · 加入后在多人游戏列表中进入房间" : "加入后启动游戏，在多人游戏列表中进入房间", !running, idle && _page.CanLaunch);
        }

        private void UpdateMembers()
        {
            IReadOnlyList<TerracottaPlayer> players = _page.Players;
            _membersCount.Text = players.Count + " 人";
            string signature = string.Join("\n", players.Select(player => player.Name + "\t" + player.Kind + "\t" + player.Vendor));
            if (signature == _membersSignature) return;
            _membersSignature = signature;
            _members.Children.Clear();
            for (int index = 0; index < players.Count; index++)
            {
                if (index > 0) _members.Children.Add(Divider());
                _members.Children.Add(MemberRow(players[index]));
            }
        }

        private FrameworkElement MemberRow(TerracottaPlayer player)
        {
            string name = string.IsNullOrWhiteSpace(player.Name) ? "玩家" : player.Name.Trim();
            bool hostRow = player.Kind == "HOST";
            string role = hostRow ? "房主" : player.Kind == "LOCAL" ? "本机" : "成员";
            var row = new Grid { MinHeight = 54 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var avatar = new Grid { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var disc = new Ellipse { Opacity = hostRow ? .22 : .12 };
            disc.SetResourceReference(Shape.FillProperty, hostRow ? "GlassPresentationAccent" : "GlassPresentationText");
            var initial = _owner.PlainText(StringInfo.GetNextTextElement(name).ToUpperInvariant());
            initial.FontSize = 14; initial.FontWeight = FontWeights.SemiBold; initial.HorizontalAlignment = HorizontalAlignment.Center; initial.VerticalAlignment = VerticalAlignment.Center;
            if (hostRow) initial.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationAccent");
            avatar.Children.Add(disc); avatar.Children.Add(initial);
            row.Children.Add(avatar);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 12, 8) };
            var label = _owner.PlainText(name); label.FontSize = 14; label.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(label);
            if (!string.IsNullOrWhiteSpace(player.Vendor))
            {
                var vendor = _owner.PlainText(player.Vendor); vendor.FontSize = 12; vendor.TextTrimming = TextTrimming.CharacterEllipsis; vendor.Margin = new Thickness(0, 1, 0, 0);
                vendor.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
                text.Children.Add(vendor);
            }
            Grid.SetColumn(text, 1); row.Children.Add(text);

            var tag = new Grid { VerticalAlignment = VerticalAlignment.Center };
            var tagFill = new Border { CornerRadius = new CornerRadius(10), Opacity = hostRow ? .16 : .08 };
            tagFill.SetResourceReference(Border.BackgroundProperty, hostRow ? "GlassPresentationAccent" : "GlassPresentationText");
            var tagText = _owner.PlainText(role); tagText.FontSize = 12; tagText.Margin = new Thickness(10, 2, 10, 3);
            tagText.SetResourceReference(TextBlock.ForegroundProperty, hostRow ? "GlassPresentationAccent" : "GlassPresentationSecondary");
            tag.Children.Add(tagFill); tag.Children.Add(tagText);
            Grid.SetColumn(tag, 2); row.Children.Add(tag);
            return row;
        }

        // ---------- Hero state ----------

        private void SetHeadline(string text, bool danger)
        {
            _title.SetResourceReference(TextBlock.ForegroundProperty, danger ? "GlassPresentationDanger" : "GlassPresentationText");
            if (_headline == text) return;
            bool first = _headline is null;
            _headline = text;
            _title.Text = text;
            if (first || _swappingFlow) { _titleMotion.Snap(1); return; }
            _titleMotion.Snap(0); _titleMotion.Retarget(1, !MotionPreferences.AllowsAnimation);
        }

        private void SetBusy(bool busy)
        {
            if (_busy == busy) return;
            _busy = busy;
            _arcPresence.Retarget(busy ? 1 : 0, !MotionPreferences.AllowsAnimation);
            UpdateFrames();
        }

        private void SetBadge(string? kind)
        {
            if (_badgeKind == kind) return;
            _badgeKind = kind;
            bool snap = !MotionPreferences.AllowsAnimation;
            if (kind is null) { _badgeMotion.Retarget(0, snap); return; }
            _badgeGlyph.Data = Geometry.Parse(kind == "check" ? CheckGlyph : AlertGlyph);
            _badgeFace.SetResourceReference(Shape.FillProperty, kind == "check" ? "GlassPresentationAccent" : "GlassPresentationDanger");
            // The badge pops in and the mark answers with a small bounce.
            _badgeMotion.Snap(snap ? 1 : 0); _badgeMotion.Retarget(1, snap);
            if (!snap) { _markMotion.Snap(.9); _markMotion.Retarget(1); }
        }

        // ---------- Frame loop: orbit and breathing ----------

        private void UpdateFrames()
        {
            bool want = !_disposed && Root.IsVisible && MotionPreferences.AllowsAnimation && (_busy || _spinSpeed > 1 || _breath > .002);
            if (want == _hooked) return;
            _hooked = want;
            _lastFrame = null;
            if (want) CompositionTarget.Rendering += OnFrame;
            else CompositionTarget.Rendering -= OnFrame;
        }

        private void OnFrame(object? sender, EventArgs args)
        {
            if (args is not RenderingEventArgs frame || _lastFrame == frame.RenderingTime) return;
            double dt = _lastFrame is { } last ? Math.Clamp((frame.RenderingTime - last).TotalSeconds, 0, .05) : 1 / 60d;
            _lastFrame = frame.RenderingTime;
            double targetSpeed = _busy ? 300 : 0;
            _spinSpeed += (targetSpeed - _spinSpeed) * (1 - Math.Exp(-dt / (_busy ? .35 : .5)));
            _arcTurn.Angle = (_arcTurn.Angle + _spinSpeed * dt) % 360;
            _breath += ((_busy ? 1 : 0) - _breath) * (1 - Math.Exp(-dt / .4));
            double pulse = Math.Sin(frame.RenderingTime.TotalSeconds * Math.PI / 1.3);
            _glowScale.ScaleX = _glowScale.ScaleY = 1 + .07 * _breath * pulse;
            _glow.Opacity = .55 + .25 * _breath * (.5 + .5 * pulse);
            if (!_busy && _spinSpeed < 1 && _breath < .002)
            {
                _spinSpeed = 0; _breath = 0; _glowScale.ScaleX = _glowScale.ScaleY = 1; _glow.Opacity = .55;
                UpdateFrames();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _flowSwap?.Abort();
            _page.Changed -= OnPageChanged;
            if (PlusKernel.Current.Initialized) PlusKernel.Current.Ipv6.Changed -= OnIpv6Changed;
            UpdateFrames();
            foreach (SpringMotion motion in new[] { _arcPresence, _badgeMotion, _titleMotion, _markMotion, _flowMotion }) motion.Dispose();
            foreach (StepRow step in _hostSteps.Concat(_joinSteps).Concat(_ipv6HostSteps).Concat(_ipv6JoinSteps)) step.Dispose();
        }

        // ---------- Building blocks ----------

        private static FrameworkElement HeroPlate(UIElement child)
        {
            GlassSurface plate = GlassPageResources.Plate(child, new Thickness(0, 0, 0, 14));
            plate.CornerRadius = new CornerRadius(20);
            plate.Padding = new Thickness(24, 20, 24, 26);
            return plate;
        }

        private static FrameworkElement SectionPlate(UIElement child)
        {
            GlassSurface plate = GlassPageResources.Plate(child, new Thickness(0, 0, 0, 14));
            plate.CornerRadius = new CornerRadius(20);
            plate.Padding = new Thickness(22, 18, 22, 12);
            return plate;
        }

        private FrameworkElement GuidePlate(string title, string note, StepRow[] steps)
        {
            var stack = new StackPanel();
            var heading = _owner.PlainText(title); heading.FontSize = 16; heading.FontWeight = FontWeights.SemiBold;
            var hint = _owner.PlainText(note); hint.FontSize = 12.5; hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(0, 3, 0, 8);
            hint.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            stack.Children.Add(heading); stack.Children.Add(hint);
            for (int index = 0; index < steps.Length; index++)
            {
                if (index > 0) stack.Children.Add(Divider());
                stack.Children.Add(steps[index].View);
            }
            return SectionPlate(stack);
        }

        private Button Primary(string text, System.Action invoke) => Pill(text, primary: true, invoke);
        private Button Secondary(string text, System.Action invoke) => Pill(text, primary: false, invoke);

        private Button Pill(string text, bool primary, System.Action invoke)
        {
            Button button = GlassPageResources.Pill(text, primary, readableWhenDisabled: true);
            button.MinWidth = primary ? 172 : 136;
            button.Margin = new Thickness(6, 0, 6, 0);
            button.Visibility = Visibility.Collapsed;
            button.Click += (_, _) => { if (_owner.Live(button)) { invoke(); _owner.Refresh(); } };
            return button;
        }

        private Button Action(string text, System.Action invoke)
        {
            var button = new Button { Content = text, Style = _owner.StyleOf("GlassPresentationButton"), MinWidth = 88, Padding = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, text);
            button.Click += (_, _) => { if (_owner.Live(button)) { invoke(); _owner.Refresh(); } };
            return button;
        }

        private Button Link(string text, System.Action invoke)
        {
            var factory = new FrameworkElementFactory(typeof(Border));
            factory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            factory.SetValue(Border.PaddingProperty, new Thickness(6, 4, 6, 4));
            factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var button = new Button { Content = text, Template = new ControlTemplate(typeof(Button)) { VisualTree = factory }, Cursor = Cursors.Hand, FontSize = 12.5, Focusable = true };
            button.SetResourceReference(Control.FontFamilyProperty, "GlassPresentationFont");
            button.SetResourceReference(Control.ForegroundProperty, "GlassPresentationSecondary");
            button.MouseEnter += (_, _) => button.SetResourceReference(Control.ForegroundProperty, "GlassPresentationAccent");
            button.MouseLeave += (_, _) => button.SetResourceReference(Control.ForegroundProperty, "GlassPresentationSecondary");
            AutomationProperties.SetName(button, text);
            button.Click += (_, _) => { if (_owner.Live(button)) { invoke(); _owner.Refresh(); } };
            return button;
        }

        private TextBlock Dot()
        {
            var dot = _owner.PlainText("·"); dot.FontSize = 12.5; dot.VerticalAlignment = VerticalAlignment.Center;
            dot.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            return dot;
        }

        private static Border Divider()
        {
            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "GlassPresentationSeparator");
            return line;
        }

        private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

        // Three peers joined in a triangle, drawn in a 24-unit box; the links stop short of each node.
        private static Geometry BuildNetworkGlyph()
        {
            Point[] nodes = { new(12, 5.5), new(5, 17.5), new(19, 17.5) };
            const double radius = 2.9, gap = radius + 1.6;
            var group = new GeometryGroup { Children = { new LineGeometry(new Point(0, 0), new Point(0, 0)), new LineGeometry(new Point(24, 24), new Point(24, 24)) } };
            foreach (Point node in nodes) group.Children.Add(new EllipseGeometry(node, radius, radius));
            for (int index = 0; index < nodes.Length; index++)
            {
                Point from = nodes[index], to = nodes[(index + 1) % nodes.Length];
                Vector direction = to - from; direction.Normalize();
                group.Children.Add(new LineGeometry(from + direction * gap, to - direction * gap));
            }
            group.Freeze();
            return group;
        }

        // An arc of the ring, starting at 12 o'clock and running clockwise for `share` of the circle.
        private static Geometry Arc(double share)
        {
            double angle = share * 2 * Math.PI, centre = Halo / 2;
            var figure = new PathFigure { StartPoint = new Point(centre, centre - Ring) };
            figure.Segments.Add(new ArcSegment(new Point(centre + Ring * Math.Sin(angle), centre - Ring * Math.Cos(angle)), new Size(Ring, Ring), 0, angle > Math.PI, SweepDirection.Clockwise, true));
            var group = new GeometryGroup { Children = { new LineGeometry(new Point(0, 0), new Point(0, 0)), new LineGeometry(new Point(Halo, Halo), new Point(Halo, Halo)), new PathGeometry(new[] { figure }) } };
            group.Freeze();
            return group;
        }
    }

    private enum StepState { Pending, Current, Done }

    /// <summary>A numbered guide step: marker (number, or a check once done), title and note, and an optional action.</summary>
    private sealed class StepRow : IDisposable
    {
        private const string CheckGlyph = "M6.5,12.5 L10.5,16.5 L17.5,8";
        internal FrameworkElement View { get; }
        private readonly Ellipse _ring = new() { StrokeThickness = 1.6 };
        private readonly Ellipse _fill = new() { Opacity = 0 };
        private readonly TextBlock _number, _title, _note;
        private readonly Path _check = new() { Data = Geometry.Parse(CheckGlyph), Width = 13, Height = 13, Stretch = Stretch.Uniform, StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Opacity = 0 };
        private readonly Button? _action;
        private readonly ScaleTransform _checkScale = new(1, 1);
        private readonly SpringMotion _doneMotion;
        private StepState? _state;

        internal StepRow(GlassTerracottaPage owner, int number, string title, Button? action)
        {
            var row = new Grid { MinHeight = 62 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var marker = new Grid { Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            _fill.SetResourceReference(Shape.FillProperty, "GlassPresentationAccent");
            _number = owner.PlainText(number.ToString(CultureInfo.InvariantCulture));
            _number.FontSize = 13; _number.FontWeight = FontWeights.SemiBold; _number.HorizontalAlignment = HorizontalAlignment.Center; _number.VerticalAlignment = VerticalAlignment.Center;
            _check.SetResourceReference(Shape.StrokeProperty, "GlassPresentationOnAccent");
            _check.RenderTransformOrigin = new Point(.5, .5); _check.RenderTransform = _checkScale;
            marker.Children.Add(_fill); marker.Children.Add(_ring); marker.Children.Add(_number); marker.Children.Add(_check);
            row.Children.Add(marker);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 12, 10) };
            _title = owner.PlainText(title); _title.FontSize = 14;
            _note = owner.PlainText(""); _note.FontSize = 12; _note.TextWrapping = TextWrapping.Wrap; _note.Margin = new Thickness(0, 2, 0, 0);
            _note.SetResourceReference(TextBlock.ForegroundProperty, "GlassPresentationSecondary");
            text.Children.Add(_title); text.Children.Add(_note);
            Grid.SetColumn(text, 1); row.Children.Add(text);

            if (action is not null)
            {
                _action = action;
                Grid.SetColumn(action, 2); row.Children.Add(action);
            }
            View = row;
            _doneMotion = new SpringMotion(marker, 0, value =>
            {
                double v = Math.Clamp(value, 0, 1);
                _fill.Opacity = v;
                _check.Opacity = v;
                _number.Opacity = 1 - v;
                _checkScale.ScaleX = _checkScale.ScaleY = .5 + .5 * Math.Clamp(value, 0, 1.15);
            }, new SpringParameters(.42, .6));
        }

        internal void Show(StepState state, string note, bool actionVisible, bool actionEnabled)
        {
            _note.Text = note;
            if (_action is not null)
            {
                _action.Visibility = actionVisible ? Visibility.Visible : Visibility.Collapsed;
                _action.IsEnabled = actionEnabled;
            }
            if (_state == state) return;
            bool first = _state is null;
            _state = state;
            _ring.SetResourceReference(Shape.StrokeProperty, state == StepState.Pending ? "GlassPresentationTrack" : "GlassPresentationAccent");
            _number.SetResourceReference(TextBlock.ForegroundProperty, state == StepState.Current ? "GlassPresentationAccent" : "GlassPresentationSecondary");
            _title.SetResourceReference(TextBlock.ForegroundProperty, state == StepState.Pending ? "GlassPresentationSecondary" : "GlassPresentationText");
            _title.FontWeight = state == StepState.Current ? FontWeights.SemiBold : FontWeights.Normal;
            _doneMotion.Retarget(state == StepState.Done ? 1 : 0, first || !MotionPreferences.AllowsAnimation);
        }

        public void Dispose() => _doneMotion.Dispose();
    }
}
