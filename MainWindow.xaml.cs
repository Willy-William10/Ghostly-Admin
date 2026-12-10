using GhostlyAdmin.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI;
using System.Globalization;
using System.IO;
using System.Net;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace GhostlyAdmin;

public sealed partial class MainWindow : Window
{
    private static readonly string[] ImageTypes = [".png", ".jpg", ".jpeg", ".webp", ".avif", ".svg"];
    private readonly AccessCodeService _accessCode = new();
    private readonly GalleryPublisherService _publisher = new();
    private GallerySettings _settings;
    private List<GalleryAsset> _assets = [];
    private readonly List<QueueEntry> _queue = [];
    private string? _singleFile;
    private string? _singlePreview;
    private string _search = "";
    private StackPanel? _bulkQueueList;
    private TextBlock? _bulkCount;
    private TextBlock? _bulkProgress;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Ghostly Admin";
        _settings = _publisher.LoadSettings();
        _ = PrepareGateAsync();
    }

    private async Task PrepareGateAsync()
    {
        try
        {
            if (!await _accessCode.IsProvisionedAsync())
            {
                Heading.Text = "Set your access code";
                Description.Text = "Choose a private code for this Windows account. It is stored as a protected verifier.";
                ContinueButton.Content = "Set access code";
            }
            else if (_accessCode.HasRememberedSession()) UnlockWorkspace();
        }
        catch (Exception ex)
        {
            Status.Text = $"Could not load local security settings: {ex.Message}";
            ContinueButton.IsEnabled = false;
        }
    }

    private async void Continue_Click(object sender, RoutedEventArgs e)
    {
        if (ContinueButton.IsEnabled is false) return;
        ContinueButton.IsEnabled = false;
        Status.Text = "";
        try
        {
            var code = CodeBox.Password;
            if (string.IsNullOrWhiteSpace(code)) throw new InvalidOperationException("Enter an access code.");
            if (!await _accessCode.IsProvisionedAsync())
            {
                if (code.Length < 12) throw new InvalidOperationException("Choose at least 12 characters for the access code.");
                await _accessCode.ProvisionAsync(code);
                CodeBox.Password = "";
                Status.Text = "Access code saved. Enter it again to unlock.";
                Heading.Text = "Welcome back";
                Description.Text = "Enter your access code to unlock Ghostly Admin.";
                ContinueButton.Content = "Continue";
            }
            else if (await _accessCode.VerifyAsync(code))
            {
                _accessCode.RememberForThreeMonths();
                CodeBox.Password = "";
                UnlockWorkspace();
            }
            else throw new InvalidOperationException("That code did not match. Please try again.");
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { if (Gate.Visibility == Visibility.Visible) ContinueButton.IsEnabled = true; }
    }

    private void UnlockWorkspace()
    {
        Gate.Visibility = Visibility.Collapsed;
        Workspace.Visibility = Visibility.Visible;
        _ = ShowDashboardAsync();
        UpdateConnectionStatus();
    }

    private async void Dashboard_Click(object sender, RoutedEventArgs e) => await NavigateSafelyAsync(() => ShowDashboardAsync());
    private void Publish_Click(object sender, RoutedEventArgs e) => ShowPublish();
    private void Bulk_Click(object sender, RoutedEventArgs e) => ShowBulk();
    private async void Published_Click(object sender, RoutedEventArgs e) => await NavigateSafelyAsync(ShowPublishedAsync);
    private async void Packages_Click(object sender, RoutedEventArgs e) => await NavigateSafelyAsync(ShowPackagesAsync);
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private async Task ShowDashboardAsync(string range = "30d")
    {
        ClearChildren(PageContent);
        AddPageHeading("Dashboard", "Your Ghostly Gallery, its recent activity, and a live view of your audience.");
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var rangePicker = new ComboBox { Width = 170, MinHeight = 42, CornerRadius = new CornerRadius(10) };
        foreach (var (label, value) in new[] { ("Last 7 days", "7d"), ("Last 30 days", "30d"), ("Last 90 days", "90d") })
            rangePicker.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        rangePicker.SelectedIndex = range == "7d" ? 0 : range == "90d" ? 2 : 1;
        toolbar.Children.Add(rangePicker);
        toolbar.Children.Add(SecondaryButton("Refresh", async (_, _) => await ShowDashboardAsync(SelectedTag(rangePicker) ?? "30d")));
        PageContent.Children.Add(toolbar);
        rangePicker.SelectionChanged += (_, _) => { if (rangePicker.SelectedItem is ComboBoxItem) _ = ShowDashboardAsync(SelectedTag(rangePicker) ?? "30d"); };
        var status = AddText("Refreshing live data…", 12, "#A8CEAF"); PageContent.Children.Add(status);

        try
        {
            _assets = await _publisher.GetAssetsAsync(_settings);
            var repository = await _publisher.GetRepositoryStatsAsync(_settings);
            var metrics = NewMetricGrid(3);
            AddMetric(metrics, 0, "PUBLISHED ASSETS", _assets.Count.ToString(CultureInfo.InvariantCulture), "Current data/assets.json catalog");
            AddMetric(metrics, 1, "COLLECTION PACKAGES", _assets.Count(IsPackage).ToString(CultureInfo.InvariantCulture), "ZIP packages in the Gallery");
            AddMetric(metrics, 2, "GITHUB STARS", repository.Stars.ToString("N0", CultureInfo.InvariantCulture), $"{repository.Name} · {repository.Forks:N0} forks");
            PageContent.Children.Add(metrics);
            var repoMetrics = NewMetricGrid(4);
            AddMetric(repoMetrics, 0, "WATCHERS", repository.Watchers.ToString("N0", CultureInfo.InvariantCulture), "GitHub subscribers");
            AddMetric(repoMetrics, 1, "OPEN ISSUES", repository.OpenIssues.ToString("N0", CultureInfo.InvariantCulture), "Repository issues and pull requests");
            AddMetric(repoMetrics, 2, "FORKS", repository.Forks.ToString("N0", CultureInfo.InvariantCulture), "Public repository forks");
            AddMetric(repoMetrics, 3, "REPOSITORY SIZE", $"{repository.SizeKb / 1024d:0.#} MB", $"Last push {repository.PushedAt[..Math.Min(10, repository.PushedAt.Length)]}");
            PageContent.Children.Add(repoMetrics);
            status.Text = $"Connected to {repository.Name} · refreshed just now.";
        }
        catch (Exception ex)
        {
            status.Text = $"Gallery data unavailable: {ex.Message}";
            PageContent.Children.Add(PrimaryButton("Open GitHub Settings", (_, _) => ShowSettings()));
        }

        PageContent.Children.Add(AddText("Gallery activity", 19, "#ECF8EE", true));
        if (string.IsNullOrWhiteSpace(_settings.PostHogPersonalApiKey) || string.IsNullOrWhiteSpace(_settings.PostHogProjectId))
        {
            PageContent.Children.Add(NewPanel(new StackPanel { Spacing = 7, Children = { AddText("Connect PostHog to see downloads, favourites, visits, and searches.", 14, "#E3F4E5", true), AddText("Add your PostHog region, project ID, and a personal API key with query:read scope in Settings. The key remains encrypted on this PC.", 12, "#A3B9A8"), PrimaryButton("Set up PostHog", (_, _) => ShowSettings()) } }));
        }
        else
        {
            try
            {
                var analytics = await _publisher.GetAnalyticsAsync(_settings, range);
                var grid = NewMetricGrid(4);
                AddMetric(grid, 0, "PAGEVIEWS", analytics.Pageviews.ToString("N0", CultureInfo.InvariantCulture), $"Last {analytics.Range[..^1]} days");
                AddMetric(grid, 1, "VISITORS", analytics.Visitors.ToString("N0", CultureInfo.InvariantCulture), "Distinct visitors");
                AddMetric(grid, 2, "DOWNLOADS", analytics.Downloads.ToString("N0", CultureInfo.InvariantCulture), "Download clicks");
                AddMetric(grid, 3, "FAVOURITES", analytics.Favorites.ToString("N0", CultureInfo.InvariantCulture), "Favorite-add events");
                PageContent.Children.Add(grid);
                var more = NewMetricGrid(5);
                AddMetric(more, 0, "ASSET VIEWS", analytics.AssetViews.ToString("N0", CultureInfo.InvariantCulture), "Wallpaper details opened");
                AddMetric(more, 1, "SEARCHES", analytics.Searches.ToString("N0", CultureInfo.InvariantCulture), "Searches submitted");
                AddMetric(more, 2, "FILTERS", analytics.Filters.ToString("N0", CultureInfo.InvariantCulture), "Filter actions");
                AddMetric(more, 3, "COLLECTION VIEWS", analytics.CollectionViews.ToString("N0", CultureInfo.InvariantCulture), "Collection visits");
                AddMetric(more, 4, "AVG VISIT", analytics.AverageVisitSeconds < 60 ? $"{analytics.AverageVisitSeconds:N0}s" : $"{analytics.AverageVisitSeconds / 60:N0}m {analytics.AverageVisitSeconds % 60:N0}s", "Foreground visit time");
                PageContent.Children.Add(more);
            }
            catch (Exception ex)
            {
                PageContent.Children.Add(NewPanel(new StackPanel { Spacing = 7, Children = { AddText("PostHog could not load analytics.", 14, "#ECF8EE", true), AddText(ex.Message, 12, "#FFB8C0"), SecondaryButton("Review PostHog settings", (_, _) => ShowSettings()) } }));
            }
        }

        var actionsPanel = NewPanel(new StackPanel { Spacing = 8, Children = { AddText("Quick actions", 16, "#ECF8EE", true), AddText("Publish one asset, review a batch, or manage collection packages.", 12, "#A3B9A8") } });
        PageContent.Children.Add(actionsPanel);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        actions.Children.Add(PrimaryButton("Publish an asset", (_, _) => ShowPublish()));
        actions.Children.Add(SecondaryButton("Bulk publish", (_, _) => ShowBulk()));
        actions.Children.Add(SecondaryButton("View packages", (_, _) => _ = ShowPackagesAsync()));
        PageContent.Children.Add(actions);
        if (_assets.Count > 0)
        {
            PageContent.Children.Add(AddText("Recently published", 18, "#ECF8EE", true));
            foreach (var asset in _assets.OrderByDescending(x => ParseDate(x.CreatedAt)).Take(5)) PageContent.Children.Add(AssetRow(asset, IsPackage(asset)));
        }
    }

    private async Task NavigateSafelyAsync(Func<Task> navigation)
    {
        try { await navigation(); }
        catch (Exception ex) { await ShowMessageAsync("Couldn't open this page", ex.Message); }
    }

    private void ShowPublish()
    {
        ClearChildren(PageContent);
        AddPageHeading("Publish an asset", "Choose a file and review its Gallery details before it is uploaded.");
        var panel = NewPanel();
        var form = new StackPanel { Spacing = 13 };
        var category = AddCategoryPicker(includePackage: true);
        form.Children.Add(Label("Collection type")); form.Children.Add(category);
        var packageFields = new StackPanel { Spacing = 9, Visibility = Visibility.Collapsed };
        var title = AddField(form, "Title", "A name people can find");
        var collection = AddBox("Collection name");
        packageFields.Children.Add(Label("Collection name")); packageFields.Children.Add(collection);
        form.Children.Add(packageFields);
        var type = AddPresetField(form, "Asset type", ["Desktop wallpaper", "Phone wallpaper", "Cursor pack", "Icon pack", "Collection package", "Other…"], "");
        var aesthetic = AddPresetField(form, "Aesthetic", ["Dark", "Light", "Minimal", "Nature", "Abstract", "Anime", "Gaming", "Fantasy", "Cyberpunk", "Vaporwave", "Retro", "Cute", "Seasonal", "Other…"], "");
        var style = AddPresetField(form, "Style", ["Minimal", "Cinematic", "3D", "Illustration", "Pixel art", "Photography", "Vector", "Anime", "Painterly", "Geometric", "Retro", "Other…"], "");
        form.Children.Add(Label("Tags · comma-separated")); var tags = AddBox("Windows, Desktop"); form.Children.Add(tags);
        var colors = AddPresetField(form, "Colors · optional", ["Black", "White", "Gray", "Red", "Orange", "Yellow", "Green", "Cyan", "Blue", "Purple", "Pink", "Brown", "Monochrome", "Multicolor", "Other / multiple…"], "", optional: true);
        var fileLabel = AddText("No file selected", 12, "#A3B9A8");
        var previewLabel = AddText("Preview image is optional", 11, "#85A38A");
        var photoPreview = new Image { Width = 520, Height = 220, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center };
        var message = AddText("", 12, "#A3B9A8");
        var pickerButton = SecondaryButton("Choose file", async (_, _) =>
        {
            _singleFile = await PickSingleFileAsync(category.SelectedIndex == 4 ? [".zip"] : [".png", ".jpg", ".jpeg", ".webp", ".avif", ".svg", ".ico", ".cur", ".ani", ".zip"]);
            if (_singleFile is not null)
            {
                title.Text = Path.GetFileNameWithoutExtension(_singleFile);
                fileLabel.Text = $"{Path.GetFileName(_singleFile)} · {FormatSize(new FileInfo(_singleFile).Length)}";
                var displayPreview = !string.IsNullOrWhiteSpace(_singlePreview) ? _singlePreview : _singleFile;
                if (displayPreview is not null) await SetLocalPreviewAsync(photoPreview, displayPreview);
            }
        });
        var previewButton = SecondaryButton("Choose preview image", async (_, _) =>
        {
            _singlePreview = await PickSingleFileAsync(ImageTypes);
            previewLabel.Text = _singlePreview is null ? "Preview image is optional" : $"Preview: {Path.GetFileName(_singlePreview)}";
            if (_singlePreview is not null) await SetLocalPreviewAsync(photoPreview, _singlePreview);
        });
        var detailsCollection = AddText("For collection packages, enter the collection and package names. ZIP uploads are listed in Collections & packages.", 11, "#85A38A");
        detailsCollection.Visibility = Visibility.Collapsed;
        form.Children.Add(pickerButton); form.Children.Add(fileLabel);
        form.Children.Add(previewButton); form.Children.Add(previewLabel);
        form.Children.Add(NewPanel(photoPreview, 0));
        form.Children.Add(detailsCollection);
        form.Children.Add(message);
        Button? publish = null;
        publish = PrimaryButton("Upload asset", async (_, _) =>
        {
            try
            {
                var selectedPath = _singleFile;
                if (string.IsNullOrWhiteSpace(selectedPath)) throw new InvalidOperationException("Choose an asset file first.");
                var isPackage = category.SelectedIndex == 4;
                if (isPackage && Path.GetExtension(selectedPath).ToLowerInvariant() != ".zip") throw new InvalidOperationException("Collection packages must be ZIP files.");
                if (!isPackage && (category.SelectedIndex is 0 or 1) && !ImageTypes.Contains(Path.GetExtension(selectedPath), StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Wallpaper collections accept image files only.");
                if (!isPackage && !ImageTypes.Contains(Path.GetExtension(selectedPath), StringComparer.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(_singlePreview)) throw new InvalidOperationException("Add a preview image for ZIP, cursor, and icon files.");
                message.Text = "Uploading file and updating the Gallery catalog…";
                publish!.IsEnabled = false;
                var details = new AssetDetails
                {
                    Title = title.Text.Trim(), Category = SelectedCategory(category), Type = type.Value,
                    Aesthetic = aesthetic.Value, Style = style.Value, Tags = tags.Text, Colors = colors.Value,
                    IsPackage = isPackage, Collection = collection.Text, Package = title.Text
                };
                var bytes = await File.ReadAllBytesAsync(selectedPath);
                var previewBytes = _singlePreview is null ? null : await File.ReadAllBytesAsync(_singlePreview);
                await _publisher.PublishAsync(_settings, Path.GetFileName(selectedPath), bytes, details, previewBytes, _singlePreview is null ? null : Path.GetFileName(_singlePreview));
                _singleFile = null; _singlePreview = null;
                message.Text = "Published successfully. The Gallery catalog has been updated.";
                if (isPackage) await ShowPackagesAsync(); else await ShowPublishedAsync();
            }
            catch (Exception ex) { message.Text = ex.Message; }
            finally { if (publish is not null) publish.IsEnabled = true; }
        });
        form.Children.Add(publish);
        panel.Child = form;
        PageContent.Children.Add(panel);
        category.SelectionChanged += (_, _) =>
        {
            var isPackage = category.SelectedIndex == 4;
            packageFields.Visibility = isPackage ? Visibility.Visible : Visibility.Collapsed;
            pickerButton.Content = isPackage ? "Choose ZIP package" : "Choose asset file";
            detailsCollection.Visibility = isPackage ? Visibility.Visible : Visibility.Collapsed;
            previewButton.Visibility = Visibility.Visible;
            previewLabel.Visibility = Visibility.Visible;
            _singleFile = null;
            _singlePreview = null;
            photoPreview.Source = null;
            photoPreview.Visibility = Visibility.Collapsed;
            fileLabel.Text = "No file selected";
        };
        category.SelectedIndex = 0;
    }

    private void ShowBulk()
    {
        _queue.Clear();
        ClearChildren(PageContent);
        AddPageHeading("Bulk publish", "Choose a whole folder or select multiple photo files, then edit titles before upload.");
        var panel = NewPanel();
        var form = new StackPanel { Spacing = 12 };
        form.Children.Add(Label("Collection type"));
        var category = AddCategoryPicker(includePackage: true); form.Children.Add(category);
        var choose = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        var filesButton = SecondaryButton("Select multiple photo files", async (_, _) => await AddFilesToQueueAsync(await PickMultipleFilesAsync(ImageTypes), false));
        var folderButton = SecondaryButton("Choose a whole folder", async (_, _) => await AddFilesToQueueAsync(await PickFolderImagesAsync(), false));
        var zipButton = SecondaryButton("Choose ZIP package(s)", async (_, _) => await AddFilesToQueueAsync(await PickMultipleFilesAsync([".zip"]), true));
        choose.Children.Add(filesButton); choose.Children.Add(folderButton); choose.Children.Add(zipButton); form.Children.Add(choose);
        var packageInfo = AddText("ZIP packages will be uploaded into the Gallery's Collections & packages view. Choose a preview image on each package row for a custom cover.", 11, "#A3B9A8"); form.Children.Add(packageInfo);
        var packageRow = new StackPanel { Spacing = 9, Visibility = Visibility.Collapsed };
        var packageCollection = AddBox("Collection name");
        var packageName = AddBox("Package name (can use each file's title)");
        packageRow.Children.Add(Label("Collection name")); packageRow.Children.Add(packageCollection);
        packageRow.Children.Add(Label("Package name")); packageRow.Children.Add(packageName);
        form.Children.Add(packageRow);
        var shared = new StackPanel { Spacing = 10 };
        var type = AddPresetField(shared, "Shared asset type", ["Desktop wallpaper", "Phone wallpaper", "Cursor pack", "Icon pack", "Other…"], "");
        var aesthetic = AddPresetField(shared, "Shared aesthetic", ["Dark", "Light", "Minimal", "Nature", "Abstract", "Anime", "Gaming", "Fantasy", "Cyberpunk", "Vaporwave", "Retro", "Cute", "Seasonal", "Other…"], "");
        var style = AddPresetField(shared, "Shared style", ["Minimal", "Cinematic", "3D", "Illustration", "Pixel art", "Photography", "Vector", "Anime", "Painterly", "Geometric", "Retro", "Other…"], "");
        var tags = AddField(shared, "Shared tags · comma-separated", "Windows, Desktop");
        var colors = AddPresetField(shared, "Shared colors · optional", ["Black", "White", "Gray", "Red", "Orange", "Yellow", "Green", "Cyan", "Blue", "Purple", "Pink", "Brown", "Monochrome", "Multicolor", "Other / multiple…"], "", optional: true);
        form.Children.Add(shared);
        var count = AddText("No files selected", 12, "#A3B9A8"); form.Children.Add(count);
        var list = new StackPanel { Spacing = 7 }; form.Children.Add(list);
        _bulkQueueList = list; _bulkCount = count;
        var progress = AddText("", 12, "#9CF5A6"); form.Children.Add(progress);
        _bulkProgress = progress;
        Button? upload = null;
        upload = PrimaryButton("Upload selected", async (_, _) =>
        {
            var pending = _queue.Where(x => x.Status != "Published").ToList();
            if (pending.Count == 0) { progress.Text = "Choose at least one file first."; return; }
            upload!.IsEnabled = false;
            try
            {
                for (var i = 0; i < pending.Count; i++)
                {
                    var entry = pending[i]; entry.Status = $"Uploading {i + 1} of {pending.Count}…"; RenderQueue(list, count);
                    try
                    {
                        var isPackage = category.SelectedIndex == 4;
                        var details = new AssetDetails
                        {
                            Title = entry.Title.Trim(), Category = SelectedCategory(category), Type = isPackage ? "package" : type.Value,
                            Aesthetic = aesthetic.Value, Style = style.Value, Tags = tags.Text, Colors = colors.Value,
                            IsPackage = isPackage, Collection = packageCollection.Text,
                            Package = string.IsNullOrWhiteSpace(packageName.Text) ? entry.Title : packageName.Text
                        };
                        var previewBytes = string.IsNullOrWhiteSpace(entry.PreviewPath) ? null : await File.ReadAllBytesAsync(entry.PreviewPath);
                        await _publisher.PublishAsync(_settings, Path.GetFileName(entry.Path), await File.ReadAllBytesAsync(entry.Path), details, previewBytes, entry.PreviewPath is null ? null : Path.GetFileName(entry.PreviewPath));
                        entry.Status = "Published";
                    }
                    catch (Exception ex) { entry.Status = $"Failed: {ex.Message}"; }
                    progress.Text = $"Finished {i + 1} of {pending.Count}.";
                    RenderQueue(list, count);
                }
            }
            finally { if (upload is not null) upload.IsEnabled = true; }
        });
        form.Children.Add(upload);
        panel.Child = form; PageContent.Children.Add(panel);
        category.SelectionChanged += (_, _) =>
        {
            var package = category.SelectedIndex == 4;
            zipButton.Visibility = package ? Visibility.Visible : Visibility.Collapsed;
            filesButton.Visibility = package ? Visibility.Collapsed : Visibility.Visible;
            folderButton.Visibility = package ? Visibility.Collapsed : Visibility.Visible;
            packageRow.Visibility = package ? Visibility.Visible : Visibility.Collapsed;
            packageInfo.Visibility = package ? Visibility.Visible : Visibility.Collapsed;
            shared.Visibility = package ? Visibility.Collapsed : Visibility.Visible;
            foreach (var entry in _queue) entry.IsPackage = package;
            RenderQueue(list, count);
        };
        zipButton.Visibility = Visibility.Collapsed;
        packageRow.Visibility = Visibility.Collapsed;
        packageInfo.Visibility = Visibility.Collapsed;
    }

    private async Task AddFilesToQueueAsync(IEnumerable<string> paths, bool packages)
    {
        var candidates = paths.ToList();
        var oversized = 0;
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            var info = new FileInfo(path);
            if (info.Length > 50L * 1024 * 1024) { oversized++; continue; }
            if ((packages && info.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) || !packages && ImageTypes.Contains(info.Extension, StringComparer.OrdinalIgnoreCase)) && !_queue.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)))
                _queue.Add(new QueueEntry { Path = path, Title = Path.GetFileNameWithoutExtension(path), IsPackage = packages });
        }
        if (_bulkQueueList is not null && _bulkCount is not null) RenderQueue(_bulkQueueList, _bulkCount);
        if (_bulkProgress is not null) _bulkProgress.Text = oversized > 0 ? $"Skipped {oversized} file(s) over the 50 MiB GitHub upload limit." : candidates.Count == 0 ? "No files selected." : "Review each title before uploading.";
        await Task.CompletedTask;
    }

    private void RenderQueue(StackPanel list, TextBlock count)
    {
        ClearChildren(list);
        count.Text = _queue.Count == 0 ? "No files selected" : $"{_queue.Count} file(s) · edit each title before upload";
        foreach (var entry in _queue)
        {
            var row = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var file = AddText(Path.GetFileName(entry.Path), 11, "#B2CDB6"); file.VerticalAlignment = VerticalAlignment.Center;
            var title = AddBox("Title"); title.Text = entry.Title; title.TextChanged += (_, _) => entry.Title = title.Text;
            var preview = SecondaryButton(string.IsNullOrWhiteSpace(entry.PreviewPath) ? "Choose cover" : "Cover selected", async (_, _) =>
            {
                var selected = await PickSingleFileAsync(ImageTypes);
                if (selected is not null) entry.PreviewPath = selected;
                RenderQueue(list, count);
            });
            preview.Visibility = entry.IsPackage ? Visibility.Visible : Visibility.Collapsed;
            var status = AddText(entry.Status, 10, entry.Status.StartsWith("Failed", StringComparison.Ordinal) ? "#FFADB8" : "#A3B9A8"); status.VerticalAlignment = VerticalAlignment.Center;
            var remove = SecondaryButton("Remove", (_, _) => { _queue.Remove(entry); RenderQueue(list, count); });
            Grid.SetColumn(title, 1); Grid.SetColumn(preview, 2); Grid.SetColumn(status, 3); Grid.SetColumn(remove, 4);
            row.Children.Add(file); row.Children.Add(title); row.Children.Add(preview); row.Children.Add(status); row.Children.Add(remove);
            list.Children.Add(NewPanel(row, 8));
        }
    }

    private async Task ShowPublishedAsync()
    {
        ClearChildren(PageContent);
        AddPageHeading("Published assets", "Browse and edit assets already present in the live Gallery catalog.");
        var message = AddText("Refreshing from GitHub…", 12, "#A3B9A8"); PageContent.Children.Add(message);
        try { _assets = await _publisher.GetAssetsAsync(_settings); message.Text = $"{_assets.Count} published asset(s)."; }
        catch (Exception ex) { message.Text = $"Couldn't load assets: {ex.Message}"; return; }
        var search = AddBox("Search published assets"); search.Text = _search; search.TextChanged += (_, _) => { _search = search.Text; RenderAssetCards(_assets.Where(MatchesSearch), false); };
        PageContent.Children.Add(search);
        var cards = new StackPanel { Spacing = 10 }; PageContent.Children.Add(cards);
        RenderAssetCards(_assets.Where(MatchesSearch), false, cards);
        // An empty-state prompt is intentionally shown only when the Gallery truly has no assets.
        if (_assets.Count == 0) PageContent.Children.Add(AddText("No assets published yet. After the first upload, this page shows your Gallery catalog.", 13, "#A3B9A8"));
    }

    private async Task ShowPackagesAsync()
    {
        ClearChildren(PageContent);
        AddPageHeading("Collections & packages", "Manage ZIP packages that appear in the public Gallery's Collections & packages view.");
        PageContent.Children.Add(PrimaryButton("Upload a ZIP package", (_, _) => ShowPublishForPackage()));
        var message = AddText("Loading packages…", 12, "#A3B9A8"); PageContent.Children.Add(message);
        try
        {
            _assets = await _publisher.GetAssetsAsync(_settings);
            var packages = _assets.Where(IsPackage).ToList();
            message.Text = $"{packages.Count} collection package(s).";
            if (packages.Count == 0) PageContent.Children.Add(AddText("No collection packages have been published yet.", 13, "#A3B9A8"));
            else RenderAssetCards(packages, true);
        }
        catch (Exception ex) { message.Text = $"Couldn't load packages: {ex.Message}"; }
    }

    private void ShowPublishForPackage()
    {
        ShowPublish();
        // Collection package is the fifth item in the native collection picker.
        var picker = PageContent.Descendants<ComboBox>().FirstOrDefault();
        if (picker is not null) picker.SelectedIndex = 4;
    }

    private void RenderAssetCards(IEnumerable<GalleryAsset> source, bool packages, StackPanel? target = null)
    {
        target ??= new StackPanel { Spacing = 10 };
        if (target.Parent is null) PageContent.Children.Add(target);
        ClearChildren(target);
        foreach (var asset in source)
        {
            var detail = packages && IsPackage(asset) ? $"{asset.Collection}  /  {asset.Package}" : $"{asset.Category.Replace('-', ' ')}  ·  {asset.Aesthetic}  ·  {asset.Style}";
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(13) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 4, Children = { AddText(asset.Title, 14, "#ECF8EE", true), AddText(detail, 11, "#A3B9A8"), AddText($"{asset.File}  ·  {asset.Size}", 10, "#69866D") } };
            var thumb = CreateAssetPreview(asset);
            Grid.SetColumn(thumb, 0); Grid.SetColumn(text, 1);
            var edit = SecondaryButton("Edit details", async (_, _) => await EditAssetAsync(asset));
            var remove = SecondaryButton("Remove", async (_, _) => await RemoveAssetAsync(asset));
            Grid.SetColumn(edit, 2); Grid.SetColumn(remove, 3);
            row.Children.Add(thumb); row.Children.Add(text); row.Children.Add(edit); row.Children.Add(remove);
            target.Children.Add(NewPanel(row, 0));
        }
    }

    private Image CreateAssetPreview(GalleryAsset asset)
    {
        var path = ResolvePreviewPath(asset);
        var image = new Image { Width = 136, Height = 84, Stretch = Stretch.Uniform };
        if (string.IsNullOrWhiteSpace(path))
        {
            image.Source = LocalGhostImage();
            image.Stretch = Stretch.Uniform;
            return image;
        }
        try { image.Source = new BitmapImage(new Uri(RawAssetUrl(path))); }
        catch { image.Source = LocalGhostImage(); image.Stretch = Stretch.Uniform; }
        image.ImageFailed += (_, _) => { image.Source = LocalGhostImage(); image.Stretch = Stretch.Uniform; };
        return image;
    }

    private static string ResolvePreviewPath(GalleryAsset asset) => string.IsNullOrWhiteSpace(asset.Preview) && ImageTypes.Contains(Path.GetExtension(asset.File), StringComparer.OrdinalIgnoreCase) ? asset.File : asset.Preview;

    private string RawAssetUrl(string path)
    {
        var escapedPath = string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        return $"https://raw.githubusercontent.com/{Uri.EscapeDataString(_settings.Owner)}/{Uri.EscapeDataString(_settings.Repository)}/{Uri.EscapeDataString(_settings.Branch)}/{escapedPath}";
    }

    private static BitmapImage LocalGhostImage() => new(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "GhostlyCyber.png")));

    private async Task EditAssetAsync(GalleryAsset asset)
    {
        var form = new StackPanel { Spacing = 10, MinWidth = 380 };
        var title = AddField(form, "Title", "Title"); title.Text = asset.Title;
        var type = AddPresetField(form, "Asset type", ["Desktop wallpaper", "Phone wallpaper", "Cursor pack", "Icon pack", "Collection package", "Other…"], asset.Type);
        var aesthetic = AddPresetField(form, "Aesthetic", ["Dark", "Light", "Minimal", "Nature", "Abstract", "Anime", "Gaming", "Fantasy", "Cyberpunk", "Vaporwave", "Retro", "Cute", "Seasonal", "Other…"], asset.Aesthetic);
        var style = AddPresetField(form, "Style", ["Minimal", "Cinematic", "3D", "Illustration", "Pixel art", "Photography", "Vector", "Anime", "Painterly", "Geometric", "Retro", "Other…"], asset.Style);
        var tags = AddField(form, "Tags · comma-separated", "Tags"); tags.Text = string.Join(", ", asset.Tags);
        var colors = AddPresetField(form, "Colors", ["Black", "White", "Gray", "Red", "Orange", "Yellow", "Green", "Cyan", "Blue", "Purple", "Pink", "Brown", "Monochrome", "Multicolor", "Other / multiple…"], string.Join(", ", asset.Colors), optional: true);
        var collection = AddField(form, "Collection", "Collection"); collection.Text = asset.Collection;
        var package = AddField(form, "Package", "Package"); package.Text = asset.Package;
        var previewPath = "";
        var currentPreview = ResolvePreviewPath(asset);
        var previewImage = new Image { Width = 340, Height = 180, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(currentPreview))
        {
            try { previewImage.Source = new BitmapImage(new Uri(RawAssetUrl(currentPreview))); }
            catch { previewImage.Source = LocalGhostImage(); }
        }
        else previewImage.Source = LocalGhostImage();
        form.Children.Add(NewPanel(previewImage, 8));
        var previewStatus = AddText(string.IsNullOrWhiteSpace(currentPreview) ? "No preview image yet" : "Current preview image", 11, "#A3B9A8");
        form.Children.Add(previewStatus);
        form.Children.Add(SecondaryButton("Choose or replace preview image", async (_, _) =>
        {
            var selected = await PickSingleFileAsync(ImageTypes);
            if (selected is null) return;
            previewPath = selected;
            previewStatus.Text = $"New preview: {Path.GetFileName(selected)}";
            await SetLocalPreviewAsync(previewImage, selected);
        }));
        var dialog = new ContentDialog { Title = "Edit asset details", Content = form, PrimaryButtonText = "Save", CloseButtonText = "Cancel", XamlRoot = PageContent.XamlRoot, DefaultButton = ContentDialogButton.Primary };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            var details = new AssetDetails { Title = title.Text, Category = asset.Category, Type = type.Value, Aesthetic = aesthetic.Value, Style = style.Value, Tags = tags.Text, Colors = colors.Value, IsPackage = IsPackage(asset), Collection = collection.Text, Package = package.Text };
            await _publisher.UpdateAssetAsync(_settings, asset, details);
            if (!string.IsNullOrWhiteSpace(previewPath)) await _publisher.UpdatePreviewAsync(_settings, asset, Path.GetFileName(previewPath), await File.ReadAllBytesAsync(previewPath));
            if (IsPackage(asset)) await ShowPackagesAsync(); else await ShowPublishedAsync();
        }
        catch (Exception ex) { await ShowMessageAsync("Update failed", ex.Message); }
    }

    private async Task RemoveAssetAsync(GalleryAsset asset)
    {
        var confirm = new ContentDialog { Title = "Remove from the Gallery?", Content = $"Remove '{asset.Title}' from the public catalog? The uploaded file will remain in the repository.", PrimaryButtonText = "Remove from Gallery", CloseButtonText = "Cancel", XamlRoot = PageContent.XamlRoot, DefaultButton = ContentDialogButton.Close };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
        try { await _publisher.RemoveFromGalleryAsync(_settings, asset); await ShowPublishedAsync(); }
        catch (Exception ex) { await ShowMessageAsync("Remove failed", ex.Message); }
    }

    private void ShowSettings()
    {
        ClearChildren(PageContent);
        AddPageHeading("Settings", "Securely connect GitHub and PostHog. These settings stay encrypted for this Windows account.");
        var panel = NewPanel();
        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(AddText("GitHub publishing", 18, "#ECF8EE", true));
        var owner = AddField(form, "Repository owner", "Willy-William10"); owner.Text = _settings.Owner;
        var repo = AddField(form, "Repository", "Ghostly-Gallery"); repo.Text = _settings.Repository;
        var branch = AddField(form, "Branch", "main"); branch.Text = _settings.Branch;
        var folder = AddField(form, "Assets folder", "assets"); folder.Text = _settings.AssetFolder;
        var metadata = AddField(form, "Gallery data file", "data/assets.json"); metadata.Text = _settings.MetadataFile;
        form.Children.Add(Label("Fine-grained GitHub token · Contents read/write"));
        var token = new PasswordBox { PlaceholderText = string.IsNullOrWhiteSpace(_settings.Token) ? "Paste a new token" : "Saved securely · leave blank to keep" , MinHeight = 42, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 7) };
        form.Children.Add(token);
        var feedback = AddText("", 12, "#9CF5A6"); form.Children.Add(feedback);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        var save = PrimaryButton("Save settings", (_, _) =>
        {
            try
            {
                var next = ReadSettingsFields(owner, repo, branch, folder, metadata, token);
                _publisher.SaveSettings(next); _settings = next; UpdateConnectionStatus();
                feedback.Text = "Settings saved securely for this Windows account.";
            }
            catch (Exception ex) { feedback.Text = ex.Message; }
        });
        var test = SecondaryButton("Test connection", async (_, _) =>
        {
            try { var next = ReadSettingsFields(owner, repo, branch, folder, metadata, token); feedback.Text = await _publisher.TestConnectionAsync(next); _settings = next; }
            catch (Exception ex) { feedback.Text = ex.Message; }
        });
        actions.Children.Add(save); actions.Children.Add(test); form.Children.Add(actions);
        form.Children.Add(AddText("Use a fine-grained token scoped to this repository with Contents read/write access. Do not reuse a token that was shared in a text file.", 11, "#7C9A81"));

        form.Children.Add(new Border { Height = 1, Background = Brush("#25402C"), Margin = new Thickness(0, 12, 0, 8) });
        form.Children.Add(AddText("PostHog analytics", 18, "#ECF8EE", true));
        form.Children.Add(AddText("Read visits, pageviews, downloads, favourites, asset views, searches, and collection visits. Your personal API key is only sent to your selected PostHog host.", 12, "#A3B9A8"));
        form.Children.Add(Label("PostHog region"));
        var region = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(10), MinHeight = 42 };
        region.Items.Add(new ComboBoxItem { Content = "US Cloud", Tag = "us" });
        region.Items.Add(new ComboBoxItem { Content = "EU Cloud", Tag = "eu" });
        region.Items.Add(new ComboBoxItem { Content = "Self-hosted / custom", Tag = "custom" });
        region.SelectedIndex = _settings.PostHogAppHost.Contains("eu.posthog.com", StringComparison.OrdinalIgnoreCase) ? 1 : _settings.PostHogAppHost.Contains("us.posthog.com", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        var appHost = AddField(form, "PostHog app host", "https://us.posthog.com"); appHost.Text = _settings.PostHogAppHost;
        var ingestHost = AddField(form, "PostHog ingestion host", "https://us.i.posthog.com"); ingestHost.Text = _settings.PostHogIngestHost;
        region.SelectionChanged += (_, _) =>
        {
            switch (SelectedTag(region))
            {
                case "us": appHost.Text = "https://us.posthog.com"; ingestHost.Text = "https://us.i.posthog.com"; break;
                case "eu": appHost.Text = "https://eu.posthog.com"; ingestHost.Text = "https://eu.i.posthog.com"; break;
            }
        };
        var projectId = AddField(form, "Project ID", "Shown in PostHog project settings"); projectId.Text = _settings.PostHogProjectId;
        var projectKey = AddField(form, "Project API key · public project key", "phc_…"); projectKey.Text = _settings.PostHogProjectKey;
        form.Children.Add(Label("Personal API key · query:read permission"));
        var postHogKey = new PasswordBox { PlaceholderText = string.IsNullOrWhiteSpace(_settings.PostHogPersonalApiKey) ? "Paste PostHog personal API key" : "Saved securely · leave blank to keep", MinHeight = 42, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 7) };
        form.Children.Add(postHogKey);
        var postHogFeedback = AddText("", 12, "#9CF5A6"); form.Children.Add(postHogFeedback);
        var postHogActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        postHogActions.Children.Add(PrimaryButton("Save PostHog settings", (_, _) =>
        {
            try
            {
                var next = ReadSettingsFields(owner, repo, branch, folder, metadata, token);
                next.PostHogAppHost = appHost.Text.Trim(); next.PostHogIngestHost = ingestHost.Text.Trim();
                next.PostHogProjectId = projectId.Text.Trim(); next.PostHogProjectKey = projectKey.Text.Trim();
                next.PostHogPersonalApiKey = string.IsNullOrWhiteSpace(postHogKey.Password) ? _settings.PostHogPersonalApiKey : postHogKey.Password.Trim();
                _publisher.SaveSettings(next); _settings = next;
                postHogFeedback.Text = "PostHog settings saved encrypted on this PC.";
            }
            catch (Exception ex) { postHogFeedback.Text = ex.Message; }
        }));
        postHogActions.Children.Add(SecondaryButton("Test PostHog connection", async (_, _) =>
        {
            try
            {
                var next = ReadSettingsFields(owner, repo, branch, folder, metadata, token);
                next.PostHogAppHost = appHost.Text.Trim(); next.PostHogIngestHost = ingestHost.Text.Trim();
                next.PostHogProjectId = projectId.Text.Trim(); next.PostHogProjectKey = projectKey.Text.Trim();
                next.PostHogPersonalApiKey = string.IsNullOrWhiteSpace(postHogKey.Password) ? _settings.PostHogPersonalApiKey : postHogKey.Password.Trim();
                postHogFeedback.Text = await _publisher.TestPostHogAsync(next);
            }
            catch (Exception ex) { postHogFeedback.Text = ex.Message; }
        }));
        form.Children.Add(postHogActions);
        form.Children.Add(AddText("Analytics counts reflect events the Gallery sends to this PostHog project. If tracking is not configured on the public Gallery, these metrics will show zero until it is.", 11, "#7C9A81"));
        panel.Child = form; PageContent.Children.Add(panel);
    }

    private GallerySettings ReadSettingsFields(TextBox owner, TextBox repo, TextBox branch, TextBox folder, TextBox metadata, PasswordBox token) => new()
    {
        Owner = owner.Text.Trim(), Repository = repo.Text.Trim(), Branch = branch.Text.Trim(),
        AssetFolder = folder.Text.Trim(), MetadataFile = metadata.Text.Trim(),
        Token = string.IsNullOrWhiteSpace(token.Password) ? _settings.Token : token.Password.Trim(),
        PostHogAppHost = _settings.PostHogAppHost, PostHogIngestHost = _settings.PostHogIngestHost,
        PostHogProjectId = _settings.PostHogProjectId, PostHogProjectKey = _settings.PostHogProjectKey,
        PostHogPersonalApiKey = _settings.PostHogPersonalApiKey
    };

    private void UpdateConnectionStatus()
    {
        var connected = !string.IsNullOrWhiteSpace(_settings.Token);
        ConnectionStatus.Text = connected ? "GITHUB TOKEN SAVED" : "NOT CONNECTED";
        ConnectionStatus.Foreground = Brush(connected ? "#9FE0BD" : "#A3B9A8");
        SidebarConnection.Text = connected ? $"Ready · {_settings.Owner}/{_settings.Repository}" : "Connect GitHub in Settings";
    }

    private ComboBox AddCategoryPicker(bool includePackage)
    {
        var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 42, CornerRadius = new CornerRadius(10) };
        combo.Items.Add(new ComboBoxItem { Content = "PC wallpaper", Tag = "wallpapers" });
        combo.Items.Add(new ComboBoxItem { Content = "Phone wallpaper", Tag = "phone-wallpapers" });
        combo.Items.Add(new ComboBoxItem { Content = "Cursor pack", Tag = "cursors" });
        combo.Items.Add(new ComboBoxItem { Content = "Icon pack", Tag = "icons" });
        if (includePackage) combo.Items.Add(new ComboBoxItem { Content = "Collection package (ZIP)", Tag = "packages" });
        combo.SelectedIndex = 0;
        return combo;
    }

    private static string SelectedCategory(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "wallpapers";
    private static bool IsPackage(GalleryAsset asset) => !string.IsNullOrWhiteSpace(asset.Collection + asset.CollectionId + asset.Package + asset.PackageId) || asset.Category == "packages";
    private bool MatchesSearch(GalleryAsset asset) => string.Join(' ', asset.Title, asset.Category, asset.Collection, asset.Package, asset.Aesthetic, asset.Style, string.Join(' ', asset.Tags)).Contains(_search, StringComparison.OrdinalIgnoreCase);

    private async Task<string?> PickSingleFileAsync(string[] extensions)
    {
        var picker = new FileOpenPicker(); foreach (var extension in extensions) picker.FileTypeFilter.Add(extension);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private static async Task SetLocalPreviewAsync(Image image, string path)
    {
        try
        {
            if (!ImageTypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            {
                image.Source = null; image.Visibility = Visibility.Collapsed; return;
            }
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
            image.Visibility = Visibility.Visible;
        }
        catch { image.Source = null; image.Visibility = Visibility.Collapsed; }
    }

    private async Task<List<string>> PickMultipleFilesAsync(string[] extensions)
    {
        var picker = new FileOpenPicker(); foreach (var extension in extensions) picker.FileTypeFilter.Add(extension);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        return (await picker.PickMultipleFilesAsync()).Select(x => x.Path).ToList();
    }

    private async Task<List<string>> PickFolderImagesAsync()
    {
        var picker = new FolderPicker(); picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return [];
        try { return Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories).Where(x => ImageTypes.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase)).ToList(); }
        catch (Exception ex) { if (_bulkProgress is not null) _bulkProgress.Text = $"Couldn't read that folder: {ex.Message}"; return []; }
    }

    private async Task ShowMessageAsync(string title, string text)
    {
        var dialog = new ContentDialog { Title = title, Content = text, CloseButtonText = "OK", XamlRoot = PageContent.XamlRoot };
        await dialog.ShowAsync();
    }

    private void AddPageHeading(string title, string subtitle)
    {
        PageContent.Children.Add(AddText(title, 30, "#ECF8EE", true));
        PageContent.Children.Add(AddText(subtitle, 13, "#A3B9A8"));
    }

    private static void ClearChildren(Panel panel)
    {
        // UIElementCollection.Clear() has terminated WinUI in production navigation; remove entries through IList instead.
        while (panel.Children.Count > 0) panel.Children.RemoveAt(panel.Children.Count - 1);
    }

    private static TextBox AddField(StackPanel parent, string label, string placeholder)
    {
        parent.Children.Add(Label(label)); var field = AddBox(placeholder); parent.Children.Add(field); return field;
    }

    private static TextBox AddBox(string placeholder) => new() { PlaceholderText = placeholder, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 42, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 7) };
    private static PresetField AddPresetField(StackPanel parent, string label, string[] choices, string value, bool optional = false)
    {
        parent.Children.Add(Label(label));
        var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 42, CornerRadius = new CornerRadius(10) };
        if (optional) combo.Items.Add(new ComboBoxItem { Content = "No color selected", Tag = "" });
        foreach (var choice in choices) combo.Items.Add(new ComboBoxItem { Content = choice, Tag = choice == "Other…" || choice == "Other / multiple…" ? "__custom" : choice });
        var custom = AddBox("Enter a custom value");
        custom.Text = value;
        var existing = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(item => string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));
        var isCustom = !string.IsNullOrWhiteSpace(value) && existing is null;
        combo.SelectedItem = isCustom ? combo.Items.OfType<ComboBoxItem>().First(item => item.Tag?.ToString() == "__custom") : existing ?? combo.Items[optional ? 0 : 0];
        custom.Visibility = isCustom || (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "__custom" ? Visibility.Visible : Visibility.Collapsed;
        combo.SelectionChanged += (_, _) => custom.Visibility = (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "__custom" ? Visibility.Visible : Visibility.Collapsed;
        parent.Children.Add(combo);
        parent.Children.Add(custom);
        return new PresetField(combo, custom);
    }
    private static TextBlock Label(string text) => AddText(text, 12, "#B2CDB6", true);
    private static TextBlock AddText(string text, double size, string color, bool bold = false) => new() { Text = text, FontSize = size, Foreground = Brush(color), FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, TextWrapping = TextWrapping.Wrap };
    private static SolidColorBrush Brush(string value) => new(ColorHelper.FromArgb(255, Convert.ToByte(value[1..3], 16), Convert.ToByte(value[3..5], 16), Convert.ToByte(value[5..7], 16)));
    private static Border NewPanel(UIElement? child = null, double padding = 16) => new() { Child = child, Padding = new Thickness(padding), Background = Brush("#101911"), BorderBrush = Brush("#25402C"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18) };
    private static Button PrimaryButton(string text, RoutedEventHandler click) { var b = new Button { Content = text, Background = Brush("#32B84A"), Foreground = Brush("#FFFFFF"), BorderBrush = Brush("#68E87B"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CornerRadius = new CornerRadius(11), Padding = new Thickness(16, 9, 16, 9), MinHeight = 42 }; b.Click += click; return b; }
    private static Button SecondaryButton(string text, RoutedEventHandler click) { var b = new Button { Content = text, CornerRadius = new CornerRadius(11), Padding = new Thickness(14, 8, 14, 8), MinHeight = 40 }; b.Click += click; return b; }
    private void AddMetric(Grid grid, int column, string label, string value, string detail)
    {
        var stack = new StackPanel { Spacing = 7, Children = { AddText(label, 10, "#A3B9A8"), AddText(value, 21, "#ECF8EE", true), AddText(detail, 10, "#85A38A") } };
        var card = NewPanel(stack, 16); Grid.SetColumn(card, column); grid.Children.Add(card);
    }

    private static Grid NewMetricGrid(int columns)
    {
        var grid = new Grid { ColumnSpacing = 11, Margin = new Thickness(0, 3, 0, 3) };
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return grid;
    }

    private static string? SelectedTag(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private Border AssetRow(GalleryAsset asset, bool package) => NewPanel(new StackPanel { Spacing = 4, Children = { AddText(asset.Title, 14, "#ECF8EE", true), AddText(package ? $"{asset.Collection}  /  {asset.Package}" : $"{asset.Category} · {asset.Aesthetic} · {asset.Style}", 11, "#A3B9A8"), AddText(asset.File, 10, "#69866D") } });
    private static DateTimeOffset ParseDate(string value) => DateTimeOffset.TryParse(value, out var date) ? date : DateTimeOffset.MinValue;
    private static string FormatSize(long bytes) => bytes > 1024 * 1024 ? $"{bytes / 1024d / 1024d:0.#} MB" : $"{bytes / 1024d:0} KB";

    private sealed class QueueEntry
    {
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public string? PreviewPath { get; set; }
        public bool IsPackage { get; set; }
        public string Status { get; set; } = "Ready";
    }

    private sealed class PresetField(ComboBox selector, TextBox custom)
    {
        public string Value => (selector.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "__custom" ? custom.Text.Trim() : (selector.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
    }
}

internal static class VisualTreeHelpers
{
    public static IEnumerable<T> Descendants<T>(this DependencyObject root) where T : DependencyObject
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
