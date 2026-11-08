// AoQ Mod Manager v2: navigation contract (WP1; implemented by UI/Navigator.cs + Host, WP2).
// A stack: home tab column -> a child menu (its own tab column + "< Back") -> sub pages / mod detail views.
// Close always closes everything. Main thread only.
using System;
using System.Collections.Generic;
using AoQModManager.Model;

namespace AoQModManager.Services
{
    internal interface INavigator
    {
        bool IsOpen { get; }
        /// The menu whose tab column is shown (home = MenuDef.HomeId).
        MenuDef CurrentMenu { get; }
        PageDef CurrentPage { get; }
        /// Bottom = home page of the current menu, top = CurrentPage.
        IReadOnlyList<PageDef> Stack { get; }
        /// Null/null opens the home menu (the manager's own page first, spec 4.4). Unknown ids fall back to home.
        void Open(string menuId = null, string pageId = null);
        void Close();
        /// Pushes a page (sub page, mod detail, settings of a mod) on top of the current one.
        void Push(PageDef page);
        /// Pops one level; at the root of a child menu returns to the home column; at home does nothing.
        void Back();
        /// Switches the tab of the current menu (clears pushed pages).
        void ShowTab(PageDef page);
        /// Re-read getters / rebuild dynamic pages now (ModMenu.Refresh()).
        void Refresh();
        /// Footer messages (the same footer used for tooltips): result text, red error text.
        void ShowResult(string text);
        void ShowError(string text);
        /// Opened(menuId or null for home), Closed: for ModMenu.Events and child menus' OnOpen/OnClose.
        event Action<string> Opened;
        event Action Closed;
    }
}
