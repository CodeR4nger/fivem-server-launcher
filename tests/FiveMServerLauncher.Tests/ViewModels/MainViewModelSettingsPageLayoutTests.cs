using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FiveMServerLauncher.Core.Enums;
using FiveMServerLauncher.Domain;
using FiveMServerLauncher.Localization;
using FiveMServerLauncher.Service;
using FiveMServerLauncher.Tests.Launch;
using FiveMServerLauncher.Tests.Service;
using FiveMServerLauncher.ViewModels;
using FiveMServerLauncher.Views;

namespace FiveMServerLauncher.Tests.ViewModels;

// The Settings page (ticket 09) at the minimum window size (1000×640), in every shipped
// language, on both tabs: nothing is clipped, long descriptions wrap, and the segmented
// controls write the same state the rest of the shell reads.
public partial class MainViewModelTests
{
    private static readonly string[] GeneralTabControls =
    [
        "PreferredClientSegments", "AutoLaunchSwitch", "WebLinksSwitch", "MinimizeToTraySwitch",
        "LanguagePicker", "AnimationsSegments", "VersionText", "CheckForUpdatesButton", "UpdateCheckLine"
    ];

    private static readonly string[] DevModeTabControls =
    [
        "DevClientSegments", "DevGameBuildPicker", "DevPureModePicker", "DevLaunchButton", "DevLaunchSecondButton"
    ];

    private static readonly string[] FiveMDataTabControls =
    [
        "FiveMDataGroups", "FiveMDataBackups", "FiveMDataClearButton", "FiveMDataSelectAllButton", "FiveMDataResult"
    ];

    private static readonly Dictionary<SettingsTab, (string Panel, string[] Controls)> SettingsTabPanels = new()
    {
        [SettingsTab.General] = ("GeneralTab", GeneralTabControls),
        [SettingsTab.DevMode] = ("DevModeTab", DevModeTabControls),
        [SettingsTab.FiveMData] = ("FiveMDataTab", FiveMDataTabControls)
    };

    public static TheoryData<string, SettingsTab> ShippedLanguagesTimesSettingsTabs()
    {
        var data = new TheoryData<string, SettingsTab>();

        foreach (var language in Localizer.ShippedLanguageOptions)
        {
            foreach (var tab in Enum.GetValues<SettingsTab>())
            {
                data.Add(language.Tag, tab);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ShippedLanguagesTimesSettingsTabs))]
    public void SettingsPage_AtMinimumSize_ShouldClipNothing(string languageTag, SettingsTab tab)
    {
        // Given the real window at its minimum size, in the given language, every client
        // installed (the widest segmented control) and the longest About line showing
        var problems = RunOnSta(() =>
        {
            var cleaner = new FakeFiveMDataCleaner
            {
                Result = new CleanResult(false, 0, Enum.GetValues<FiveMDataOption>(), IsBackedUp: true),
                Backups = { FakeFiveMDataCleaner.FullBackup() }
            };
            var (window, vm) = ShowSettings(
                languageTag, new FakeReleaseFeed { ThrowOnCheckCount = 2 }, dataCleaner: cleaner);

            try
            {
                vm.CheckForUpdatesAsync().GetAwaiter().GetResult();

                // When the tab is shown (FiveM data: after a clean that left everything, the
                // longest outcome, with everything selected again)
                vm.SettingsTab = tab;
                vm.FiveMData.ToggleSelectAllCommand.Execute(null);
                vm.FiveMData.ClearAsync().GetAwaiter().GetResult();
                vm.FiveMData.ToggleSelectAllCommand.Execute(null);
                window.UpdateLayout();

                var page = SettingsPage(window);
                var shown = (FrameworkElement)page.FindName(SettingsTabPanels[tab].Panel);
                var hidden = SettingsTabPanels.Where(other => other.Key != tab)
                    .Select(other => (FrameworkElement)page.FindName(other.Value.Panel));
                var scroller = (ScrollViewer)page.FindName("SettingsScroller");
                var problems = RegionProblems(window, "settings header", (FrameworkElement)page.FindName("SettingsHeader"))
                    .Concat(RegionProblems(window, $"{tab} tab", shown)
                        // The tab scrolls: it may run past the window, never past its viewport's width.
                        .Where(problem => !problem.Contains("reaches outside the window")))
                    .ToList();

                // FiveM data's actions are pinned under the list: whole, and inside the window
                if (tab == SettingsTab.FiveMData)
                {
                    problems.AddRange(RegionProblems(
                        window, "FiveM data actions", (FrameworkElement)page.FindName("FiveMDataActions")));
                }

                if (hidden.Any(panel => panel.IsVisible))
                {
                    problems.Add("another tab is shown too");
                }

                if (shown.ActualWidth > scroller.ViewportWidth + 0.5)
                {
                    problems.Add($"the tab is {shown.ActualWidth:0} wide in a {scroller.ViewportWidth:0} viewport");
                }

                foreach (var name in SettingsTabPanels[tab].Controls)
                {
                    if (page.FindName(name) is not FrameworkElement { IsVisible: true })
                    {
                        problems.Add($"{name} is not shown");
                    }
                }

                return problems;
            }
            finally
            {
                window.Close();
            }
        });

        // Then the header and the tab are whole (descriptions wrap instead of clipping)
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void SettingsPage_WithNoClientInstalled_ShouldShowTheNoteInsteadOfTheSegments()
    {
        // Given no client installed
        var (segments, note) = RunOnSta(() =>
        {
            var (window, _) = ShowSettings("en", installLocator: new FakeClientInstallLocator { Executables = [] });

            try
            {
                var page = SettingsPage(window);
                return (((FrameworkElement)page.FindName("PreferredClientSegments")).IsVisible,
                    ((TextBlock)page.FindName("NoClientNote")).Text);
            }
            finally
            {
                window.Close();
            }
        });

        // Then the row says so instead of an empty control
        Assert.False(segments);
        Assert.Equal("No client installed", note);
    }

    [Fact]
    public void PreferredClientSegments_ShouldShareTheStateOfTheOpenClientButton()
    {
        // Given every client installed, FiveM preferred
        var (fromSegments, fromViewModel) = RunOnSta(() =>
        {
            var (window, vm) = ShowSettings("en");

            try
            {
                var segments = (ListBox)SettingsPage(window).FindName("PreferredClientSegments");

                // When RedM is picked in Settings
                segments.SelectedItem = vm.AvailableOpenClients.Single(c => c.Client == GameClient.RedM);
                var label = vm.OpenClientLabel;

                // and Enhanced is picked from the bottom-bar button
                vm.ChoosePreferredClientCommand.Execute(
                    vm.AvailableOpenClients.Single(c => c.Client == GameClient.FiveMEnhanced));
                window.UpdateLayout();

                return (label, ((InstalledClientOption)segments.SelectedItem).Client);
            }
            finally
            {
                window.Close();
            }
        });

        // Then each side shows the other's pick
        Assert.Equal("Open RedM", fromSegments);
        Assert.Equal(GameClient.FiveMEnhanced, fromViewModel);
    }

    [Fact]
    public void AnimationsSegments_WhenMinimalPicked_ShouldTurnMotionOffAtOnce()
    {
        // Given motion on
        var (setting, motion) = RunOnSta(() =>
        {
            var (window, vm) = ShowSettings("en");

            try
            {
                Assert.True(Motion.GetIsEnabled(window));
                var segments = (ListBox)SettingsPage(window).FindName("AnimationsSegments");

                // When Minimal is picked
                segments.SelectedValue = InterfaceAnimations.Minimal;

                return (vm.InterfaceAnimations, Motion.GetIsEnabled(window));
            }
            finally
            {
                window.Close();
            }
        });

        // Then the setting is Minimal and the window's motion switch is already off
        Assert.Equal(InterfaceAnimations.Minimal, setting);
        Assert.False(motion);
    }

    [Fact]
    public void SettingsTabs_WhenDevModePicked_ShouldShowTheDevModeTab()
    {
        // Given the Settings page on General
        var (current, devShown) = RunOnSta(() =>
        {
            var (window, vm) = ShowSettings("en");

            try
            {
                var page = SettingsPage(window);

                // When the Dev mode tab is picked
                ((ListBox)page.FindName("SettingsTabs")).SelectedValue = SettingsTab.DevMode;
                window.UpdateLayout();

                return (vm.SettingsTab, ((FrameworkElement)page.FindName("DevModeTab")).IsVisible);
            }
            finally
            {
                window.Close();
            }
        });

        // Then
        Assert.Equal(SettingsTab.DevMode, current);
        Assert.True(devShown);
    }

    [Fact]
    public void DevClientSegments_WhenRedMPicked_ShouldSwitchTheDevClient()
    {
        // Given the Dev mode tab
        var client = RunOnSta(() =>
        {
            var (window, vm) = ShowSettings("en");

            try
            {
                vm.SettingsTab = SettingsTab.DevMode;
                window.UpdateLayout();

                // When RedM is picked
                ((ListBox)SettingsPage(window).FindName("DevClientSegments")).SelectedValue = GameClient.RedM;

                return vm.DevClient;
            }
            finally
            {
                window.Close();
            }
        });

        // Then
        Assert.Equal(GameClient.RedM, client);
    }

    [Fact]
    public void FiveMDataTab_ShouldListEachOptionAsANamedCheckBoxWithLinesBetweenThem()
    {
        // Given the FiveM data tab
        var (names, separators, selected) = RunOnSta(() =>
        {
            var (window, vm) = ShowSettings("en", dataCleaner: new FakeFiveMDataCleaner());

            try
            {
                vm.SettingsTab = SettingsTab.FiveMData;
                window.UpdateLayout();
                var rows = (ItemsControl)SettingsPage(window).FindName("FiveMDataGroups");
                var boxes = Descendants<CheckBox>(rows).ToList();

                // When the first box is ticked
                boxes[0].IsChecked = true;

                return (
                    boxes.Select(AutomationProperties.GetName).ToList(),
                    Descendants<Border>(rows).Where(border => border.Name == "Separator").Select(border => border.IsVisible).ToList(),
                    vm.FiveMData.Rows.Select(row => row.IsSelected).ToList());
            }
            finally
            {
                window.Close();
            }
        });

        // Then
        Assert.Equal(
            [
                "Server cache", "FiveM cache", "In-game browser cache", "Logs", "Crash reports",
                "In-game browser data", "Keybinds", "FiveM settings", "Graphics settings", "Saved server data (KVP)",
                "Server cache (second client)", "In-game browser cache (second client)",
                "In-game browser data (second client)", "Saved server data (second client)"
            ],
            names);
        Assert.Equal(
            [false, true, true, true, true, false, true, true, true, true, false, true, true, true],
            separators);
        Assert.Equal([true, .. Enumerable.Repeat(false, 13)], selected);
    }

    [Fact]
    public void FiveMDataTab_WhenFiveMIsNotFound_ShouldShowOnlyTheNote()
    {
        // Given / When
        var (note, options, actions) = RunOnSta(() =>
        {
            var (window, vm) = ShowSettings("en", dataCleaner: new FakeFiveMDataCleaner { Sizes = null });

            try
            {
                vm.SettingsTab = SettingsTab.FiveMData;
                window.UpdateLayout();
                var page = SettingsPage(window);
                return (
                    ((FrameworkElement)page.FindName("FiveMDataNotFound")).IsVisible,
                    ((FrameworkElement)page.FindName("FiveMDataOptions")).IsVisible,
                    ((FrameworkElement)page.FindName("FiveMDataActions")).IsVisible);
            }
            finally
            {
                window.Close();
            }
        });

        // Then
        Assert.True(note);
        Assert.False(options);
        Assert.False(actions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FiveMDataBackups_ShouldAlwaysShowAndExplainAnEmptyList(bool hasBackup)
    {
        // Given / When
        var (section, note, buttons) = RunOnSta(() =>
        {
            var cleaner = new FakeFiveMDataCleaner();

            if (hasBackup)
            {
                cleaner.Backups.Add(FakeFiveMDataCleaner.FullBackup());
            }

            var (window, vm) = ShowSettings("en", dataCleaner: cleaner);

            try
            {
                vm.SettingsTab = SettingsTab.FiveMData;
                window.UpdateLayout();
                var backups = (FrameworkElement)SettingsPage(window).FindName("FiveMDataBackups");
                return (
                    backups.IsVisible,
                    ((FrameworkElement)SettingsPage(window).FindName("FiveMDataNoBackups")).IsVisible,
                    Descendants<Button>(backups).Count());
            }
            finally
            {
                window.Close();
            }
        });

        // Then
        Assert.True(section);
        Assert.Equal(!hasBackup, note);
        Assert.Equal(hasBackup ? 1 : 0, buttons);
    }

    [Fact]
    public void FiveMDataBackups_RestoreButton_ShouldAskAboutItsOwnBackup()
    {
        // Given a tab with one backup
        var (name, question) = RunOnSta(() =>
        {
            var cleaner = new FakeFiveMDataCleaner { Backups = { FakeFiveMDataCleaner.FullBackup() } };
            var (window, vm) = ShowSettings("en", dataCleaner: cleaner);

            try
            {
                vm.SettingsTab = SettingsTab.FiveMData;
                window.UpdateLayout();
                var button = Descendants<Button>((FrameworkElement)SettingsPage(window).FindName("FiveMDataBackups")).Single();

                // When
                button.Command.Execute(button.CommandParameter);
                return (AutomationProperties.GetName(button), vm.ConfirmText);
            }
            finally
            {
                window.Close();
            }
        });

        // Then
        Assert.StartsWith("Restore ", name);
        Assert.Contains(name["Restore ".Length..], question);
    }

    private static SettingsPage SettingsPage(MainWindow window) =>
        (SettingsPage)((MainView)window.FindName("ShellContent")).FindName("SettingsPage");

    private static (MainWindow Window, MainViewModel ViewModel) ShowSettings(
        string languageTag,
        FakeReleaseFeed? releaseFeed = null,
        FakeClientInstallLocator? installLocator = null,
        FakeFiveMDataCleaner? dataCleaner = null)
    {
        var (window, vm) = ShowShell(
            languageTag,
            installLocator: installLocator ?? AllClientsInstalled(),
            releaseFeed: releaseFeed,
            dataCleaner: dataCleaner);
        vm.NavigateAsync(AppPage.Settings).GetAwaiter().GetResult();
        window.UpdateLayout();
        return (window, vm);
    }
}
