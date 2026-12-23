using Haptics.Lab;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using WpfControls = System.Windows.Controls;

namespace Haptics.Windows.Tests;

public class ShowcaseTests
{
    [Fact]
    public void InspectorAndLabUseWpfGridsWithMica() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        Assert.Equal("Mica", window.WindowBackdropType.ToString());
        Assert.Equal(7, Assert.IsType<WpfControls.GridView>(window.InspectorList.View).Columns.Count);
        Assert.Equal(3, Assert.IsType<WpfControls.GridView>(window.GatesList.View).Columns.Count);
        Assert.Equal(6, Assert.IsType<WpfControls.GridView>(window.ExperimentsList.View).Columns.Count);
        Assert.Equal(5, Assert.IsType<WpfControls.GridView>(window.RunsList.View).Columns.Count);
        Assert.NotEmpty(window.GatesList.Items);
        Assert.NotEmpty(window.ExperimentsList.Items);
        window.ExperimentsList.SelectedIndex = 0;
        Assert.IsType<ShowcaseWindow.GridRow>(window.ExperimentsList.SelectedItem);
        Assert.Equal("The Showcase engine is not running.", window.InspectorStats.Text);
    });

    [Fact]
    public void DoubleClickingRunOpensItsDirectoryWhenSummaryIsMissing() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        string? opened = null;
        window.OpenRunPath = path => opened = path;
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var row = new ShowcaseWindow.GridRow(["time", "EXP-000", "PASS", "BUILD", "detail"], directory);
        ((WpfControls.TabItem)window.LabTabs.Items[2]).Content = null;
        var host = new System.Windows.Window { Content = window.RunsList, Width = 800, Height = 400 };
        window.RunsList.Items.Add(row);
        host.Show();
        host.UpdateLayout();
        var item = Assert.IsType<WpfControls.ListViewItem>(window.RunsList.ItemContainerGenerator.ContainerFromItem(row));
        window.RunsList.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
            System.Windows.Input.MouseButton.Left)
        {
            RoutedEvent = WpfControls.Control.MouseDoubleClickEvent,
            Source = item,
        });
        Assert.Equal(directory, opened);
        host.Close();
    });

    [Fact]
    public void EvaluationKeepsCloseOffAcrossSettingsChanges() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        window.ReportOperationError = (title, message) => Assert.Fail($"{title}: {message}");
        ObservationPipeline? engine = null;
        Assert.True(window.TryStartEngine(pipeline => engine = pipeline));
        Assert.NotNull(engine);
        Assert.Equal(Haptics.Core.EffectProfile.Focused, engine.Policy.Config.Profile);
        Assert.Equal(0.8, engine.Policy.Config.IntensityScale);
        Assert.False(engine.Policy.Config.CloseButtonHoverEnabled);

        window.IntensitySlider.Value = 3;
        Assert.Equal(0.3, engine.Policy.Config.IntensityScale);
        window.StyleBox.SelectedIndex = 2;
        Assert.False(engine.Policy.Config.CloseButtonHoverEnabled);
        window.StyleBox.SelectedIndex = 1;
        Assert.False(engine.Policy.Config.CloseButtonHoverEnabled);
    });

    [Theory]
    [InlineData(true, "turned on")]
    [InlineData(false, "turned off")]
    public void ToggleActivityReportsTheObservedDirection(bool on, string expected)
    {
        var element = new Haptics.Core.ElementSnapshot
        {
            ProcessId = 100, ControlType = "CheckBox", IsToggle = true, IsToggledOn = on,
        };
        var e = new Haptics.Core.SemanticEvent(Haptics.Core.SemanticEventKind.ToggleChanged, 1, 0, 0,
            100, "CheckBox", element.ElementKey, null, 1, [], false, 0, element);
        var policy = new Haptics.Core.HapticPolicy(
            Haptics.Core.PolicyConfig.Sample(Haptics.Core.EffectProfile.Focused, 0.55), _ => "app")
        {
            ConsentGiven = true, OutputRouteVerified = true,
        };
        var decision = policy.Evaluate(e, 0);
        Assert.Equal("Step", decision.Intent?.Waveform);
        Assert.Contains(expected, ShowcaseWindow.Friendly(decision));
    }

    [Fact]
    public void SetupExplainsPrimingAndActivityDoesNotClaimPhysicalEvidence()
    {
        OnStaThread(() =>
        {
            using var window = new ShowcaseWindow();
            var controls = Descendants(window).ToList();
            var text = controls.OfType<WpfControls.TextBlock>().Select(c => c.Text)
                .Concat(controls.OfType<System.Windows.Documents.Run>().Select(r => r.Text)).ToList();
            Assert.Contains("Start here", text);
            Assert.Contains(text, t => t.Contains("1. Connect:", StringComparison.Ordinal));
            Assert.Contains(text, t => t.Contains("2. Feel:", StringComparison.Ordinal));
            Assert.Contains(text, t => t.Contains("3. Explore:", StringComparison.Ordinal));
            Assert.Equal("Engine activity", window.ActivityExpander.Header);
            Assert.Contains(text, t => t.Contains("not proof of a felt pulse", StringComparison.Ordinal));
            Assert.Contains(text, t => t.Contains("not proof that a device accepted or anyone felt a pulse", StringComparison.Ordinal));
            Assert.DoesNotContain("What you just felt", text);
            Assert.Equal("Haptic intensity", AutomationProperties.GetName(window.IntensitySlider));
            window.IntensitySlider.Value = 3;
            Assert.Equal("30%", window.IntensityLabel.Text);
            Assert.Equal(1, window.StyleBox.SelectedIndex);
            window.StyleBox.SelectedIndex = 0;
            Assert.Equal("Tab/inline-link Hover and slider detents/limits", window.StyleHint.Text);
            Assert.Equal(7, window.VocabularyPanel.Children.Count);
            Assert.Equal("Stage", window.StageTab.Header);
            Assert.False(window.VisualDemoSwitch.IsChecked);
            Assert.Contains(text, t => t.Contains("Turn on Visual demo", StringComparison.Ordinal));
            Assert.NotNull(window.InspectorList);
            Assert.NotNull(window.LabTabs);
            Assert.Null(window.ResultPath);
        });
    }

    [Theory]
    [InlineData("Hover", "Land")]
    [InlineData("Click", "Land · big")]
    [InlineData("Step", "Detent")]
    [InlineData("Collide", "Edge")]
    public void StagePreviewShowsTheVisualVocabularyWithoutClaimingPhysicalOutput(string waveform, string label) =>
        OnStaThread(() =>
        {
            using var window = new ShowcaseWindow();
            window.PreviewVisualCue(waveform);

            Assert.Equal(label, window.StageCueTitle.Text);
            Assert.Contains("Visual-only preview", window.StageCueStatus.Text);
            Assert.Contains("No haptic controller is captured", window.StageCueStatus.Text);
            Assert.Contains("visual cue", window.StageCueWaveform.Text);
            Assert.NotEmpty(window.StageCanvas.Children);
            Assert.False(window.VisualDemoSwitch.IsChecked);
        });

    [Fact]
    public void DesktopRippleOverlayStaysClickThroughAndNonActivating() => OnStaThread(() =>
    {
        using var overlay = new CursorRippleOverlay();
        overlay.Play(HapticVisualCue.ForWaveform("Step"), 200, 200);

        Assert.True(overlay.IsVisible);
        Assert.True(overlay.IsConfiguredClickThrough);
        Assert.False(overlay.ShowActivated);
        Assert.False(overlay.IsHitTestVisible);
        overlay.Hide();
    });

    [Fact]
    public void VisualDemoUsesObserveOnlyDryRunWithoutStartingAnOutputRoute() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        ObservationPipeline? started = null;

        window.ConfigureVisualDemoMode(true, pipeline => started = pipeline);
        window.SetComparisonPresentation(false);

        Assert.NotNull(started);
        Assert.Equal(Haptics.Core.HapticsMode.ObserveOnly, started.Policy.Config.Mode);
        Assert.False(started.Policy.Config.CloseButtonHoverEnabled);
        Assert.True(started.Policy.ConsentGiven);
        Assert.False(started.Policy.OutputRouteVerified);
        Assert.Equal(Haptics.Core.OutputRoutes.DryRun, started.Route);
        Assert.False(started.Running);
        Assert.True(window.VisualDemoSwitch.IsChecked);
        Assert.False(window.EngineSwitch.IsEnabled);
        Assert.False(window.CompareButton.IsEnabled);
        Assert.Contains("Visual demo active", window.StatusText.Text, StringComparison.OrdinalIgnoreCase);

        window.IntensitySlider.Value = window.IntensitySlider.Value > 5 ? 3 : 8;
        window.StyleBox.SelectedIndex = 2;
        Assert.Equal(Haptics.Core.HapticsMode.ObserveOnly, started.Policy.Config.Mode);
        Assert.False(started.Policy.Config.CloseButtonHoverEnabled);
        Assert.False(started.Policy.OutputRouteVerified);

        window.ConfigureVisualDemoMode(false, null);
        window.SetComparisonPresentation(false);
        Assert.False(window.VisualDemoSwitch.IsChecked);
        Assert.True(window.EngineSwitch.IsEnabled);
        Assert.True(window.CompareButton.IsEnabled);
    });

    [Fact]
    public void AccessibilityTogglesAndBlindingDoNotNeedClicks() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        var peer = new ToggleButtonAutomationPeer(window.BoostSwitch);
        ((IToggleProvider)peer).Toggle();
        Assert.False(window.BoostSwitch.IsChecked);
        ((IToggleProvider)peer).Toggle();
        Assert.True(window.BoostSwitch.IsChecked);

        window.SetComparisonPresentation(true);
        Assert.Equal(Visibility.Hidden, window.FeelSettings.Visibility);
        Assert.False(window.VocabularyPanel.IsEnabled);
        Assert.False(window.StageTab.IsEnabled);
        Assert.False(window.InspectorTab.IsEnabled);
        Assert.False(window.LabTab.IsEnabled);
        Assert.Equal(Visibility.Hidden, window.ActivityList.Visibility);
        Assert.Equal("Stop comparison", window.CompareButton.Content);
        Assert.True(window.CompareButton.IsEnabled);
        Assert.True(window.EngineSwitch.IsEnabled); // Off and Stop remain available.
        window.SetComparisonPresentation(false);
        Assert.Equal(Visibility.Visible, window.FeelSettings.Visibility);
        Assert.True(window.VocabularyPanel.IsEnabled);
        Assert.True(window.StageTab.IsEnabled);
        Assert.True(window.InspectorTab.IsEnabled);
        Assert.True(window.LabTab.IsEnabled);
        Assert.Equal(Visibility.Visible, window.ActivityList.Visibility);
        Assert.Equal("Compare styles", window.CompareButton.Content);
        Assert.True(window.CompareButton.IsEnabled);
    });

    [Fact]
    public void FailedComparisonCreationReportsTheFilesystemErrorWithoutStarting()
    {
        var root = Haptics.Core.ArtifactLocator.FindRepoRoot(AppContext.BaseDirectory)!;
        var directory = Path.Combine(root, "artifacts", "showcase-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var blocked = Path.Combine(directory, "blocked-run");
            File.WriteAllText(blocked, "A file cannot also be the run directory.");
            OnStaThread(() =>
            {
                using var window = new ShowcaseWindow();
                var errors = new List<(string Title, string Message)>();
                window.ReportOperationError = (title, message) => errors.Add((title, message));
                window.StyleBox.SelectedIndex = 2;
                window.IntensitySlider.Value = 3;
                Assert.False(window.TryStartComparison(() => ExperimentSession.Start("EXP-090", "physical", blocked)));
                Assert.Equal("Couldn't start the comparison", Assert.Single(errors).Title);
                Assert.Contains("no result was reported", errors[0].Message);
                Assert.Contains(blocked, errors[0].Message);
                Assert.Null(window.ResultPath);
                Assert.Equal(Visibility.Visible, window.FeelSettings.Visibility);
                Assert.Equal("Compare styles", window.CompareButton.Content);
                Assert.True(window.InspectorTab.IsEnabled);
                Assert.True(window.VocabularyPanel.IsEnabled);
                Assert.Equal(2, window.StyleBox.SelectedIndex);
                Assert.Equal(3, window.IntensitySlider.Value);
                Assert.True(window.EngineSwitch.IsChecked);
                Assert.False(File.Exists(Path.Combine(directory, "result.json")));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeStartupFailureRollsBackAndReportsWithoutStartingWorkers(bool wrapped) => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        var errors = new List<(string Title, string Message)>();
        window.ReportOperationError = (title, message) => errors.Add((title, message));
        ObservationPipeline? attempted = null;
        Assert.False(window.TryStartEngine(pipeline =>
        {
            attempted = pipeline;
            var error = new System.ComponentModel.Win32Exception(5, "Test startup denied");
            throw wrapped ? new InvalidOperationException("Message window thread failed to start.", error) : error;
        }));
        Assert.NotNull(attempted);
        Assert.False(attempted.Running);
        Assert.False(attempted.Policy.ConsentGiven);
        Assert.False(attempted.Policy.OutputRouteVerified);
        Assert.False(window.EngineSwitch.IsChecked);
        Assert.Equal("Showcase engine off", window.StatusText.Text);
        Assert.Equal("Couldn't start the Showcase engine", Assert.Single(errors).Title);
        Assert.Contains("Test startup denied", errors[0].Message);
        Assert.Contains("engine is off", errors[0].Message);
        Assert.Null(window.ResultPath);
    });

    [Fact]
    public void ShowcaseEngineStaysPausedWhenAnotherOutputOwnerHoldsTheLease() => OnStaThread(() =>
    {
        var name = $@"Local\HapticsEverywhereTest-{Guid.NewGuid():N}";
        using var owner = OutputOwnership.Create("tray", name);
        Assert.True(owner.TryAcquire());
        using var window = new ShowcaseWindow();
        var contender = OutputOwnership.Create("Showcase", name);
        var started = false;
        Assert.False(window.TryStartEngine(_ => started = true, contender));
        Assert.False(started);
        Assert.False(window.EngineSwitch.IsChecked);
        Assert.Contains("another engine owns haptics", window.StatusText.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Turn on Visual demo", window.StatusHint.Text, StringComparison.OrdinalIgnoreCase);
    });

    [Theory]
    [InlineData("Land")]
    [InlineData("Land big")]
    [InlineData("Detent")]
    [InlineData("Edge")]
    public void OneShotFeelRunsWhileAnotherOutputOwnerHoldsTheLease(string waveform) => OnStaThread(() =>
    {
        var name = $@"Local\HapticsEverywhereTest-{Guid.NewGuid():N}";
        using var owner = OutputOwnership.Create("tray", name);
        using var preview = OutputOwnership.Create("Showcase", name);
        using var acquiredSignal = new ManualResetEventSlim();
        using var releaseSignal = new ManualResetEventSlim();
        var acquired = false;
        var ownerThread = new Thread(() =>
        {
            acquired = owner.TryAcquire();
            acquiredSignal.Set();
            releaseSignal.Wait();
            owner.Dispose();
        }) { IsBackground = true };
        ownerThread.Start();

        try
        {
            Assert.True(acquiredSignal.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(acquired);
            Assert.False(preview.TryAcquire());
            using var window = new ShowcaseWindow();
            string? sentWaveform = null;
            var cooperativeSent = false;

            ShowcaseWindow.SendPreview(waveform, false, _ => cooperativeSent = true, sent => sentWaveform = sent);
            Assert.Equal(waveform, sentWaveform);
            Assert.False(cooperativeSent);
        }
        finally
        {
            releaseSignal.Set();
            Assert.True(ownerThread.Join(TimeSpan.FromSeconds(5)));
        }
    });

    [Fact]
    public void SuccessfulCooperativePreviewDoesNotAlsoRunOneShot()
    {
        var oneShotSent = false;
        ShowcaseWindow.SendPreview("Align", true, _ => true, _ => oneShotSent = true);
        Assert.False(oneShotSent);
    }

    [Fact]
    public void OneShotFeelDoesNotAcquireOutputOwnershipWhenEngineIsOff() => OnStaThread(() =>
    {
        using var nextOwner = OutputOwnership.Create("tray", $@"Local\HapticsEverywhereTest-{Guid.NewGuid():N}");
        var outputSent = false;

        ShowcaseWindow.RunOneShotPreview(() => outputSent = true);
        Assert.True(outputSent);
        Assert.True(nextOwner.TryAcquire());
    });

    [Fact]
    public void CooperativeFeelDoesNotNeedShowcaseOutputOwnership()
    {
        using var owner = OutputOwnership.Create("tray", $@"Local\HapticsEverywhereTest-{Guid.NewGuid():N}");
        Assert.True(owner.TryAcquire());
        var sent = false;
        Assert.True(ShowcaseWindow.TryCooperativePreview(true, "Align", waveform => sent = waveform == "Align"));
        Assert.True(sent);
    }

    [Fact]
    public void DeviceRemovalClearsShowcaseMappingForReconnectPriming() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        using var pipeline = new ObservationPipeline(Haptics.Core.PolicyConfig.Sample(Haptics.Core.EffectProfile.Focused, 0.8));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var bank = (ControllerBank)typeof(ShowcaseWindow).GetField("_bank", flags)!.GetValue(window)!;
        var events = (ConcurrentQueue<PipelineEvent>)typeof(ShowcaseWindow)
            .GetField("_events", flags)!.GetValue(window)!;
        var controller = (CapturedController)RuntimeHelpers.GetUninitializedObject(typeof(CapturedController));
        bank.AddDiscovered(new ControllerDiscoveryResult(
            new Dictionary<long, CapturedController> { [12] = controller }, "discovered"));
        bank.ApplyTo(pipeline);
        pipeline.Event += events.Enqueue;
        typeof(ShowcaseWindow).GetField("_pipeline", flags)!.SetValue(window, pipeline);

        typeof(ObservationPipeline).GetMethod("OnDeviceChanged", flags)!.Invoke(pipeline, [12L, false]);
        typeof(ShowcaseWindow).GetMethod("Drain", flags)!.Invoke(window, null);

        Assert.DoesNotContain(12, bank.Map.Keys);
        Assert.DoesNotContain(12, pipeline.Controllers!.Keys);
    });

    [Fact]
    public void UnexpectedOperationErrorsStillPropagateAfterEngineRollback() => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        var reported = false;
        window.ReportOperationError = (_, _) => reported = true;
        ObservationPipeline? attempted = null;
        var error = new InvalidOperationException("Unexpected handler bug");
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => window.TryStartEngine(pipeline =>
        {
            attempted = pipeline;
            throw error;
        })));
        Assert.NotNull(attempted);
        Assert.False(attempted.Policy.ConsentGiven);
        Assert.False(window.EngineSwitch.IsChecked);
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => window.TryStartComparison(() => throw error)));
        Assert.False(reported);
        Assert.Null(window.ResultPath);
    });

    [Fact]
    public void DemoKeepsRealAccessibleSemantics() => OnStaThread(() =>
    {
        var demo = new ShowcaseDemo();
        var sliderPeer = new SliderAutomationPeer(demo.DemoSlider);
        Assert.Equal(AutomationControlType.Slider, sliderPeer.GetAutomationControlType());
        var range = Assert.IsAssignableFrom<IRangeValueProvider>(sliderPeer.GetPattern(PatternInterface.RangeValue));
        Assert.Equal(0, range.Minimum);
        Assert.Equal(100, range.Maximum);
        Assert.Equal(50, range.Value);
        Assert.Equal(AutomationControlType.Tab, new TabControlAutomationPeer(demo.DemoTabs).GetAutomationControlType());
        Assert.Equal(0, demo.DemoTabs.SelectedIndex);
        Assert.True(new PasswordBoxAutomationPeer(demo.DemoPassword).IsPassword());
        var dropdown = new ComboBoxAutomationPeer(demo.DemoDropdown);
        Assert.Equal(AutomationControlType.ComboBox, dropdown.GetAutomationControlType());
        Assert.NotNull(dropdown.GetPattern(PatternInterface.ExpandCollapse));

        var controls = Descendants(demo).ToList();
        Assert.Contains(controls, c => c is WpfControls.Menu);
        Assert.Contains(controls, c => c is WpfControls.ToolBar);
        Assert.Equal(4, controls.OfType<WpfControls.GroupBox>().Count());
        Assert.Equal(3, controls.OfType<WpfControls.RadioButton>().Count());
        Assert.Equal(2, controls.OfType<WpfControls.CheckBox>().Count());
        foreach (var check in controls.OfType<WpfControls.CheckBox>())
        {
            var provider = Assert.IsAssignableFrom<IToggleProvider>(new CheckBoxAutomationPeer(check).GetPattern(PatternInterface.Toggle));
            check.IsChecked = false;
            Assert.Equal(ToggleState.Off, provider.ToggleState);
            check.IsChecked = true;
            Assert.Equal(ToggleState.On, provider.ToggleState);
        }

        foreach (var toggle in controls.OfType<ToggleButton>().Where(t => t.GetType() == typeof(ToggleButton)))
        {
            var provider = Assert.IsAssignableFrom<IToggleProvider>(new ToggleButtonAutomationPeer(toggle).GetPattern(PatternInterface.Toggle));
            toggle.IsChecked = true;
            Assert.Equal(ToggleState.On, provider.ToggleState);
        }
        Assert.Equal(3, controls.OfType<WpfControls.Button>().Count(b => b.Width == 64 && b.Height == 88));
        Assert.Equal(4, controls.OfType<WpfControls.Button>().Count(b => b.Width == 9 && b.Height == 9));
    });

    [Theory]
    [InlineData(1440, 940, false)]
    [InlineData(1440, 940, true)]
    [InlineData(900, 720, false)]
    [InlineData(900, 720, true)]
    public void LayoutAndThemeWorkWithoutShowingAWindow(int width, int height, bool dark) => OnStaThread(() =>
    {
        using var window = new ShowcaseWindow();
        // Local dictionaries only: a WPF Application belongs to the real executable, never to a test thread.
        window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
        {
            Theme = dark ? Wpf.Ui.Appearance.ApplicationTheme.Dark : Wpf.Ui.Appearance.ApplicationTheme.Light,
        });
        window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        window.Width = width;
        window.UpdateLayoutForWidth();
        var content = (FrameworkElement)window.Content;
        content.Measure(new System.Windows.Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        Assert.True(window.ExperienceGrid.ActualHeight > 200);
        Assert.True(window.DemoContent.ActualWidth > 300);
        Assert.Equal(width < 1200 ? 1 : 0, WpfControls.Grid.GetRow(window.ActivityCard));
        Assert.Equal(width < 1200 ? 2 : 1, WpfControls.Grid.GetColumnSpan(window.ActivityCard));
        Assert.True(window.StyleBox.ActualWidth >= 130);
        Assert.Equal(256, ((System.Windows.Media.Imaging.BitmapSource)window.HeroImage.Source).PixelWidth);

        Assert.Equal(width >= 1200, window.ActivityExpander.IsExpanded);
    });

    [Fact]
    public void SymbolsFitInOneUtf16Char()
    {
        var dir = Path.Combine(Haptics.Core.ArtifactLocator.FindRepoRoot(AppContext.BaseDirectory)!, "src", "Haptics.Lab");
        var source = File.ReadAllText(Path.Combine(dir, "ShowcaseWindow.xaml"));
        var names = System.Text.RegularExpressions.Regex.Matches(source, @"(?:\{ui:SymbolIcon |Symbol="")(\w+)").Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.True((int)Enum.Parse<Wpf.Ui.Controls.SymbolRegular>(n) <= 0xFFFF, n));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    internal static void OnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "STA test timed out.");
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
