// SPDX-License-Identifier: MPL-2.0
#nullable enable
using System;
using System.Collections.Generic;
using PCLLF.Wpf.Glass;
using Page = PCL.FormMain.PageType;
using Sub = PCL.FormMain.PageSubType;

namespace PCL;

internal sealed partial class GlassShellIntegration
{
    private GlassAboutPage? _about;
    private GlassHelpPage? _help;
    private GlassHelpDetailPage? _helpDetail;
    private FormMain.PageStackData? _helpDetailRoute;
    private GlassSchematicManagerPage? _schematicManager;
    private GlassLunarModulePage? _lunarModule;
    private GlassBedrockModulePage? _bedrockModule;
    private const string LunarIcon = "M14.5,2.2 A9.8,9.8 0 1 0 21.8,12.4 A7.6,7.6 0 0 1 14.5,2.2 Z";
    private const string BedrockIcon = "M12,2 L21,7 V17 L12,22 L3,17 V7 Z M12,4.4 L6.5,7.6 L12,10.8 L17.5,7.6 Z M5,9.2 V16 L11,19.4 V12.6 Z M19,9.2 L13,12.6 V19.4 L19,16 Z";

    private void OpenMorePage(Page route, Sub sub)
    {
        if (route == Page.HelpDetail)
        {
            _helpDetailRoute = _owner.PageCurrent;
            _helpDetail = new GlassHelpDetailPage((ModMain.HelpEntry)((object[])_helpDetailRoute.Additional)[0]);
            _helpDetail.Open();
            View.SetPageContent(_helpDetail);
        }
        else if (sub == Sub.OtherAbout)
        {
            _about ??= new GlassAboutPage();
            _about.Open();
            View.SetPageContent(_about);
        }
        else if (sub == Sub.OtherSchematics)
        {
            _schematicManager ??= new GlassSchematicManagerPage(_owner);
            _schematicManager.Open(_owner.GlassPreviewState is null, _owner.PageCurrent.Additional as ModMinecraft.McInstance);
            View.SetPageContent(_schematicManager);
        }
        else if (sub == Sub.OtherLunar)
        {
            _lunarModule ??= new GlassLunarModulePage();
            View.SetPageContent(_lunarModule);
        }
        else if (sub == Sub.OtherBedrock)
        {
            _bedrockModule ??= new GlassBedrockModulePage();
            View.SetPageContent(_bedrockModule);
        }
        else
        {
            _help ??= new GlassHelpPage();
            _help.Open(_owner.GlassPreviewState is null);
            View.SetPageContent(_help);
        }
    }

    internal void ReloadHelp()
    {
        _owner.PageChange(Page.Other, Sub.OtherHelp);
        _owner.Dispatcher.InvokeAsync(() => _help?.Reload());
    }

    private IReadOnlyList<GlassSidebarItem> MoreSidebar()
    {
        var items = new List<GlassSidebarItem>();
        if (FormMain.ShowMorePage(Sub.OtherHelp)) items.Add(Item("帮助", Sub.OtherHelp, GlassSidebarIcons.Help, refresh: true));
        items.Add(Item("投影管理", Sub.OtherSchematics, ResourceBrowserCatalog.Find(Sub.DownloadDataPack)!.Icon));
        items.Add(Item("Lunar Client", Sub.OtherLunar, LunarIcon));
        items.Add(Item("基岩版", Sub.OtherBedrock, BedrockIcon));
        if (FormMain.ShowMorePage(Sub.OtherAbout)) items.Add(Item("关于与鸣谢", Sub.OtherAbout, GlassSidebarIcons.About));
        if (FormMain.ShowMorePage(Sub.OtherTest)) items.Add(Item("工具百宝箱", Sub.OtherTest, GlassSidebarIcons.Toolbox));
        return items;

        GlassSidebarItem Item(string title, Sub sub, string icon, bool refresh = false) => new() {
            Label = title, IconData = icon, IsSelected = sub == _owner.GlassMoreSubPage,
            Invoked = () => _owner.PageChange(Page.Other, sub),
            Actions = refresh ? [new GlassSidebarAction { ToolTip = "刷新", IconData = ModBase.Logo.IconButtonRefresh, Invoked = ReloadHelp }]
                : Array.Empty<GlassSidebarAction>()
        };
    }
}
