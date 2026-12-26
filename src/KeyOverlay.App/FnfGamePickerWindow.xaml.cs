using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using KeyOverlay.App.Localization;
using KeyOverlay.Core.Bridge;
using Microsoft.Win32;

namespace KeyOverlay.App;

/// <summary>
/// Selector de juego para el puente de combo: lista los procesos abiertos con
/// ventana, marca los que parecen FNF, enseña exactamente qué archivos se van a
/// escribir y dónde, y permite instalar el adaptador en un clic.
///
/// La lista se genera al abrir y con «Actualizar»; también se puede elegir un
/// .exe a mano si el juego corre con permisos que Windows no deja leer.
/// </summary>
public partial class FnfGamePickerWindow : Window
{
    /// <summary>Juego elegido y resultado de la instalación (null si se canceló).</summary>
    public FnfGame? ChosenGame { get; private set; }

    public BridgeInstallResult? Result { get; private set; }

    private readonly ObservableCollection<GameEntry> _entries = new();

    public FnfGamePickerWindow()
    {
        InitializeComponent();
        GameList.ItemsSource = _entries;
        RefreshList();
    }

    // ------------------------------------------------------------ lista

    private void RefreshList()
    {
        _entries.Clear();

        FnfGame? previous = ChosenGame;
        GameEntry? select = null;

        foreach (var game in FnfGameInstaller.ListRunningGames())
        {
            var entry = new GameEntry(game);
            _entries.Add(entry);

            if (previous is not null && entry.Game.ProcessId == previous.ProcessId) select = entry;
        }

        // Si no había selección previa, se preselecciona el primer FNF detectado.
        select ??= _entries.FirstOrDefault(e => e.Game.Engine != BridgeEngine.Unknown);

        GameList.SelectedItem = select;
        if (select is null) ShowSelection(null);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshList();

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.T("GamePicker_Browse"),
            Filter = Loc.T("GamePicker_FilterExe"),
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true) return;

        var game = FnfGameInstaller.FromExecutable(dialog.FileName);
        var entry = new GameEntry(game);

        _entries.Add(entry);
        GameList.SelectedItem = entry;
        GameList.ScrollIntoView(entry);
    }

    private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ShowSelection(GameList.SelectedItem as GameEntry);

    private void ShowSelection(GameEntry? entry)
    {
        InstallButton.IsEnabled = entry is not null && entry.CanInstall;

        if (entry is null)
        {
            SelectionLabel.Text = Loc.T("GamePicker_NoSelection");
            FileList.ItemsSource = null;
            return;
        }

        var game = entry.Game;

        string where = string.IsNullOrEmpty(game.GameDirectory)
            ? Loc.T("GamePicker_DirUnknown")
            : game.GameDirectory;

        SelectionLabel.Text = Loc.F(
            "GamePicker_Selection",
            game.ProcessName,
            entry.EngineLabel,
            where);

        FileList.ItemsSource = entry.PlannedFiles.Count == 0
            ? new[] { Loc.T("GamePicker_CannotInstall") }
            : entry.PlannedFiles;
    }

    // ------------------------------------------------------------ acciones

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (GameList.SelectedItem is not GameEntry entry || !entry.CanInstall) return;

        var result = FnfGameInstaller.Install(entry.Game);

        if (!result.Ok)
        {
            MessageBox.Show(
                Loc.F("GamePicker_InstallFailed", result.Error),
                Loc.T("Product_Name"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        ChosenGame = entry.Game;
        Result = result;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>Fila de la lista: el juego más lo que se muestra en las columnas.</summary>
    private sealed class GameEntry
    {
        public GameEntry(FnfGame game)
        {
            Game = game;

            var planned = FnfGameInstaller.PlannedFiles(game);
            PlannedFiles = planned.Count > 0
                ? planned.Select(path => "• " + path).ToList()
                : new List<string>();

            EngineLabel = game.Engine == BridgeEngine.Unknown
                ? Loc.T("GamePicker_EngineUnknown")
                : BridgeScripts.DisplayNameFor(game.Engine);

            WindowTitle = game.IsRunning
                ? game.WindowTitle
                : Loc.T("GamePicker_NotRunning");

            CanInstall = game.Engine != BridgeEngine.Unknown && planned.Count > 0;
        }

        public FnfGame Game { get; }
        public string EngineLabel { get; }
        public string WindowTitle { get; }
        public List<string> PlannedFiles { get; }
        public bool CanInstall { get; }

        public string ProcessName => Game.ProcessName;
    }
}
