using System.IO;
using System.Text;
using System.Windows;
using PathGuard.Core.Models;
using PathGuard.Core.Services;
using PathGuard.Core.Storage;

namespace PathGuard.App;

public partial class MainWindow : Window
{
    private readonly SqliteHistoryStore _store = new(new DpapiValueProtector());
    private readonly EnvironmentRegistryService _registry = new();
    private readonly List<VariableDisplayItem> _variableRows = [];
    private SnapshotDiff? _selectedDiff;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private EnvironmentScope SelectedScope => ScopeCombo.SelectedIndex == 1
        ? EnvironmentScope.Machine
        : EnvironmentScope.User;

    private string SelectedScopeDisplayName =>
        SelectedScope == EnvironmentScope.User ? "Usuário" : "Máquina";

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Erro ao carregar histórico protegido", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void CaptureButton_Click(object sender, RoutedEventArgs e)
    {
        CaptureButton.IsEnabled = false;
        try
        {
            var scope = SelectedScope;
            await _store.InitializeAsync();
            var variables = await Task.Run(() => _registry.Capture(scope));
            var snapshot = new EnvironmentSnapshot(
                Id: 0,
                CapturedAtUtc: DateTimeOffset.UtcNow,
                Scope: scope,
                Trigger: "Manual",
                ContentHash: SnapshotComparator.ComputeContentHash(scope, variables),
                Variables: variables);

            var saved = await _store.SaveIfChangedAsync(snapshot);
            StatusText.Text = saved is null
                ? "Nenhuma alteração desde o último snapshot."
                : "Snapshot criado com sucesso.";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Erro ao capturar", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            CaptureButton.IsEnabled = true;
        }
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar backup protegido",
            Filter = "Backup PathGuard (*.pgbackup)|*.pgbackup",
            DefaultExt = ".pgbackup",
            AddExtension = true,
            FileName = "PathGuard-backup.pgbackup"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var passwordPrompt = new PasswordPromptWindow("Senha do backup", confirmPassword: true) { Owner = this };
        if (passwordPrompt.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await _store.InitializeAsync();
            var snapshots = await _store.GetSnapshotsAsync(limit: int.MaxValue);
            var archive = new SnapshotArchiveService();
            await archive.ExportAsync(dialog.FileName, snapshots, passwordPrompt.Password);
            StatusText.Text = $"Backup protegido exportado ({snapshots.Count} snapshots). Guarde a senha separadamente.";
            MessageBox.Show(this, "Backup exportado. Sem a senha, não será possível importá-lo.", "Exportação concluída", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Erro ao exportar backup", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importar backup protegido",
            Filter = "Backup PathGuard (*.pgbackup)|*.pgbackup",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var passwordPrompt = new PasswordPromptWindow("Senha do backup", confirmPassword: false) { Owner = this };
        if (passwordPrompt.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var archive = new SnapshotArchiveService();
            var importedSnapshots = await archive.ImportAsync(dialog.FileName, passwordPrompt.Password);
            if (importedSnapshots.Count == 0)
            {
                throw new InvalidDataException("O backup não contém snapshots.");
            }

            await _store.InitializeAsync();
            foreach (var imported in importedSnapshots.OrderBy(snapshot => snapshot.CapturedAtUtc))
            {
                await _store.SaveSnapshotAsync(imported with { Id = 0, Trigger = "Imported" });
            }

            await RefreshAsync();
            StatusText.Text = $"Backup importado ({importedSnapshots.Count} snapshots).";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Erro ao importar backup", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotsList.SelectedItem is not EnvironmentSnapshot snapshot ||
            VariablesGrid.SelectedItems.Count == 0)
        {
            return;
        }

        var selectedItems = VariablesGrid.SelectedItems
            .Cast<VariableDisplayItem>()
            .Where(item => item.CanApply)
            .ToArray();
        if (selectedItems.Length == 0)
        {
            return;
        }
        var variablesToRestore = selectedItems
            .Where(item => item.SnapshotEntry is not null)
            .Select(item => item.SnapshotEntry!)
            .ToArray();
        var variableNamesToRemove = selectedItems
            .Where(item => item.SnapshotEntry is null && item.CurrentEntry is not null)
            .Select(item => item.CurrentEntry!.Name)
            .ToArray();
        var actions = selectedItems.Select(item => item.SnapshotEntry is null
            ? $"Remover: {item.Name}"
            : $"Restaurar: {item.Name}").ToList();
        var pathItem = selectedItems.FirstOrDefault(item => string.Equals(item.Name, "PATH", StringComparison.OrdinalIgnoreCase));
        if (pathItem is not null)
        {
            actions.AddRange(BuildPathRestorePreview(pathItem.CurrentEntry?.RawValue, pathItem.SnapshotEntry?.RawValue));
        }
        var actionList = string.Join(Environment.NewLine, actions);
        var answer = MessageBox.Show(
            this,
            $"Aplicar {selectedItems.Length} alteração(ões) ao ambiente {snapshot.Scope} usando o snapshot de {snapshot.CapturedAtUtc.LocalDateTime:dd/MM/yyyy HH:mm:ss}?\n\n{actionList}\n\nSomente as variáveis listadas serão alteradas. Aplicações abertas podem precisar ser reiniciadas.",
            "Confirmar alterações no ambiente",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        RestoreButton.IsEnabled = false;
        try
        {
            var backupVariables = await Task.Run(() => _registry.Capture(snapshot.Scope));
            var backup = new EnvironmentSnapshot(
                0,
                DateTimeOffset.UtcNow,
                snapshot.Scope,
                "BeforeRestore",
                SnapshotComparator.ComputeContentHash(snapshot.Scope, backupVariables),
                backupVariables,
                "Backup automático antes da restauração");
            var savedBackup = await _store.SaveSnapshotAsync(backup);

            await Task.Run(() => _registry.ApplySelection(snapshot.Scope, variablesToRestore, variableNamesToRemove));
            await RefreshAsync(snapshot.Id);
            StatusText.Text = $"Backup automático #{savedBackup.Id} criado; seleção aplicada. Somente as variáveis selecionadas foram alteradas.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Erro ao restaurar", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            RestoreButton.IsEnabled = VariablesGrid.SelectedItems
                .Cast<VariableDisplayItem>()
                .Any(item => item.CanApply);
        }
    }

    private void VariablesGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        RestoreButton.IsEnabled = VariablesGrid.SelectedItems
            .Cast<VariableDisplayItem>()
            .Any(item => item.CanApply);
    }

    private void VariableFilter_Changed(object sender, RoutedEventArgs e)
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(VariablesGrid.ItemsSource);
        if (view is null)
        {
            return;
        }

        view.Filter = ShowDifferencesOnlyCheckBox.IsChecked == true
            ? item => item is VariableDisplayItem row && row.CanApply
            : null;
        VariablesGrid.UnselectAll();
        RestoreButton.IsEnabled = false;
    }

    private void SensitiveValuesToggle_Changed(object sender, RoutedEventArgs e)
    {
        var revealValues = RevealSensitiveValuesCheckBox.IsChecked == true;
        foreach (var row in _variableRows)
        {
            row.ShowSensitiveValue = revealValues;
        }
        VariablesGrid.Items.Refresh();

        if (_selectedDiff is not null)
        {
            DiffText.Text = BuildDiffText(_selectedDiff, revealValues);
        }
    }

    private async void ScopeCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            await RefreshAsync();
        }
    }

    private async void SnapshotsList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (SnapshotsList.SelectedItem is not EnvironmentSnapshot snapshot)
        {
            return;
        }

        try
        {
            await PopulateSelectedSnapshotAsync(snapshot);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Erro ao comparar variáveis", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task PopulateSelectedSnapshotAsync(EnvironmentSnapshot snapshot)
    {
        VariablesGrid.UnselectAll();
        _variableRows.Clear();
        var revealValues = RevealSensitiveValuesCheckBox.IsChecked == true;
        var currentVariables = await Task.Run(() => _registry.Capture(snapshot.Scope));
        _variableRows.AddRange(SnapshotRestorePlanner.Create(snapshot.Variables, currentVariables)
            .Select(item => new VariableDisplayItem(item, revealValues)));
        VariablesGrid.ItemsSource = _variableRows;
        RestoreButton.IsEnabled = false;
        VariableFilter_Changed(this, new RoutedEventArgs());

        var previous = await _store.GetPreviousSnapshotAsync(snapshot.Scope, snapshot.Id);
        _selectedDiff = SnapshotComparator.Compare(previous, snapshot);
        DiffHeaderText.Text = BuildComparisonHeader(previous, snapshot);
        DiffText.Text = BuildDiffText(_selectedDiff, revealValues);
    }

    private async Task RefreshAsync(long? selectedSnapshotId = null)
    {
        await _store.InitializeAsync();
        var snapshots = await _store.GetSnapshotsAsync(SelectedScope, limit: 200);
        SnapshotsList.ItemsSource = snapshots;
        StatusText.Text = $"{snapshots.Count} snapshot(s) para {SelectedScopeDisplayName}.";

        if (snapshots.Count > 0)
        {
            var selection = selectedSnapshotId is null
                ? 0
                : snapshots.ToList().FindIndex(item => item.Id == selectedSnapshotId.Value);
            SnapshotsList.SelectedIndex = selection >= 0 ? selection : 0;
        }
        else
        {
            VariablesGrid.ItemsSource = null;
            _variableRows.Clear();
            _selectedDiff = null;
            RestoreButton.IsEnabled = false;
            DiffHeaderText.Text = string.Empty;
            DiffText.Text = "Nenhum snapshot ainda.";
        }
    }

    private static IReadOnlyList<string> BuildPathRestorePreview(string? currentPath, string? snapshotPath)
    {
        var pathChanges = PathDiffEngine.ComputePathDiff(currentPath, snapshotPath)
            .Where(change => change.Kind != PathEntryDiffKind.Unchanged)
            .ToArray();
        if (pathChanges.Length == 0)
        {
            return ["  PATH: sem diferenças nas entradas."];
        }

        return pathChanges.Select(change => change.Kind switch
        {
            PathEntryDiffKind.Added => $"  PATH + {change.RawEntry}",
            PathEntryDiffKind.Removed => $"  PATH - {change.RawEntry}",
            PathEntryDiffKind.Moved => $"  PATH ~ {change.RawEntry} (posição {change.OldIndex} → {change.NewIndex})",
            _ => string.Empty
        }).ToArray();
    }

    private static string BuildDiffText(SnapshotDiff diff, bool revealSensitiveValues)
    {
        var sb = new StringBuilder();

        var pathChanges = diff.PathChanges.Where(change => change.Kind != PathEntryDiffKind.Unchanged).ToArray();
        if (pathChanges.Length == 0)
        {
            sb.AppendLine("PATH: sem alterações.");
        }
        else
        {
            sb.AppendLine("PATH (uma entrada por linha):");
            foreach (var change in pathChanges)
            {
                var marker = change.Kind switch
                {
                    PathEntryDiffKind.Added => "+",
                    PathEntryDiffKind.Removed => "-",
                    PathEntryDiffKind.Moved => "~",
                    _ => " "
                };
                sb.Append(marker).Append(' ').AppendLine(change.RawEntry);
                if (change.Kind == PathEntryDiffKind.Moved)
                {
                    sb.AppendLine($"  posição {change.OldIndex} → {change.NewIndex}");
                }
            }
        }

        if (diff.VariableChanges.Count == 0)
        {
            sb.AppendLine("\nVariáveis: sem alterações.");
        }
        else
        {
            sb.AppendLine("\nVariáveis:");
            foreach (var change in diff.VariableChanges)
            {
                var marker = change.Kind switch
                {
                    VariableChangeKind.Added => "+",
                    VariableChangeKind.Removed => "-",
                    VariableChangeKind.Modified => "~",
                    _ => " "
                };
                sb.Append(marker).Append(' ').Append(change.Name).AppendLine();
                if (change.OldValue is not null)
                {
                    sb.Append("  antes: ").AppendLine(FormatVariableValue(change.Name, change.OldValue, revealSensitiveValues));
                }
                if (change.NewValue is not null)
                {
                    sb.Append("  agora: ").AppendLine(FormatVariableValue(change.Name, change.NewValue, revealSensitiveValues));
                }
            }
        }

        return sb.ToString();
    }

    private static string BuildComparisonHeader(EnvironmentSnapshot? previous, EnvironmentSnapshot selected) =>
        previous is null
            ? $"Snapshot inicial de {selected.ScopeDisplayName} — {selected.CapturedAtUtc.LocalDateTime:dd/MM/yyyy HH:mm:ss}"
            : $"Comparando {previous.CapturedAtUtc.LocalDateTime:dd/MM/yyyy HH:mm:ss} → {selected.CapturedAtUtc.LocalDateTime:dd/MM/yyyy HH:mm:ss} ({selected.ScopeDisplayName})";

    private static string FormatVariableValue(string name, string value, bool revealSensitiveValues) =>
        SensitiveVariablePolicy.MaskValue(name, value, revealSensitiveValues);

    private sealed class VariableDisplayItem
    {
        private readonly SnapshotRestoreItem _item;

        public EnvironmentVariableEntry? SnapshotEntry => _item.SnapshotEntry;
        public EnvironmentVariableEntry? CurrentEntry => _item.CurrentEntry;
        public string Name => _item.Name;
        public bool CanApply => _item.CanApply;
        public string StatusDescription => _item.Status switch
        {
            SnapshotVariableStatus.Unchanged => "Igual",
            SnapshotVariableStatus.Modified => "Alterada",
            SnapshotVariableStatus.AddedAfterSnapshot => "Adicionada depois",
            SnapshotVariableStatus.RemovedAfterSnapshot => "Removida depois",
            _ => throw new ArgumentOutOfRangeException()
        };
        public string ActionDescription => _item.Status switch
        {
            SnapshotVariableStatus.Unchanged => string.Empty,
            SnapshotVariableStatus.AddedAfterSnapshot => "Remover do ambiente",
            SnapshotVariableStatus.RemovedAfterSnapshot => "Restaurar do snapshot",
            SnapshotVariableStatus.Modified => "Restaurar do snapshot",
            _ => throw new ArgumentOutOfRangeException()
        };
        public string SnapshotValue => _item.SnapshotEntry is null
            ? "(ausente)"
            : FormatGridValue(Name, _item.SnapshotEntry.RawValue, ShowSensitiveValue);
        public string CurrentValue => _item.CurrentEntry is null
            ? "(não existe atualmente)"
            : FormatGridValue(Name, _item.CurrentEntry.RawValue, ShowSensitiveValue);

        private static string FormatGridValue(string name, string value, bool revealSensitiveValues)
        {
            if (SensitiveVariablePolicy.IsSensitive(name) || SensitiveVariablePolicy.ContainsEmbeddedCredentials(value))
            {
                return SensitiveVariablePolicy.MaskValue(name, value, revealSensitiveValues);
            }

            return string.Equals(name, "PATH", StringComparison.OrdinalIgnoreCase)
                ? string.Join(Environment.NewLine, PathDiffEngine.SplitPath(value))
                : value;
        }
        public bool ShowSensitiveValue { get; set; }

        public VariableDisplayItem(SnapshotRestoreItem item, bool showSensitiveValue)
        {
            _item = item;
            ShowSensitiveValue = showSensitiveValue;
        }
    }
}
