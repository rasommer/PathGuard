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

    private async void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (SnapshotsList.SelectedItem is not EnvironmentSnapshot snapshot ||
            VariablesGrid.SelectedItems.Count == 0)
        {
            return;
        }

        var selectedVariables = VariablesGrid.SelectedItems
            .Cast<VariableDisplayItem>()
            .Select(item => item.Entry)
            .ToArray();
        var variableNames = string.Join(Environment.NewLine, selectedVariables.Select(v => v.Name));
        var answer = MessageBox.Show(
            this,
            $"Restaurar {selectedVariables.Length} variável(is) do ambiente {snapshot.Scope} a partir do snapshot de {snapshot.CapturedAtUtc.LocalDateTime:dd/MM/yyyy HH:mm:ss}?\n\n{variableNames}\n\nAs demais variáveis não serão alteradas. Aplicações abertas podem precisar ser reiniciadas.",
            "Confirmar restauração",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        RestoreButton.IsEnabled = false;
        try
        {
            await Task.Run(() => _registry.RestoreSelected(snapshot.Scope, selectedVariables));
            VariablesGrid.UnselectAll();
            StatusText.Text = "Variáveis selecionadas restauradas. As demais variáveis não foram alteradas.";
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Erro ao restaurar", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            RestoreButton.IsEnabled = VariablesGrid.SelectedItems.Count > 0;
        }
    }

    private void VariablesGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        RestoreButton.IsEnabled = VariablesGrid.SelectedItems.Count > 0;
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

        VariablesGrid.UnselectAll();
        _variableRows.Clear();
        var revealValues = RevealSensitiveValuesCheckBox.IsChecked == true;
        _variableRows.AddRange(snapshot.Variables.Select(variable => new VariableDisplayItem(variable, revealValues)));
        VariablesGrid.ItemsSource = _variableRows;
        RestoreButton.IsEnabled = false;

        var previous = await _store.GetPreviousSnapshotAsync(snapshot.Scope, snapshot.Id);
        _selectedDiff = SnapshotComparator.Compare(previous, snapshot);
        DiffText.Text = BuildDiffText(_selectedDiff, revealValues);
    }

    private async Task RefreshAsync()
    {
        await _store.InitializeAsync();
        var snapshots = await _store.GetSnapshotsAsync(SelectedScope, limit: 200);
        SnapshotsList.ItemsSource = snapshots;
        StatusText.Text = $"{snapshots.Count} snapshot(s) para {SelectedScope}.";

        if (snapshots.Count > 0)
        {
            SnapshotsList.SelectedIndex = 0;
        }
        else
        {
            VariablesGrid.ItemsSource = null;
            _variableRows.Clear();
            _selectedDiff = null;
            RestoreButton.IsEnabled = false;
            DiffText.Text = "Nenhum snapshot ainda.";
        }
    }

    private static string BuildDiffText(SnapshotDiff diff, bool revealSensitiveValues)
    {
        var sb = new StringBuilder();

        if (diff.PathChanges.Count == 0)
        {
            sb.AppendLine("PATH: sem alterações.");
        }
        else
        {
            sb.AppendLine("PATH:");
            foreach (var change in diff.PathChanges.Where(c => c.Kind != PathEntryDiffKind.Unchanged))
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
                    sb.AppendLine($"  índice {change.OldIndex} → {change.NewIndex}");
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

    private static string FormatVariableValue(string name, string value, bool revealSensitiveValues) =>
        SensitiveVariablePolicy.MaskValue(name, value, revealSensitiveValues);

    private sealed class VariableDisplayItem
    {
        public EnvironmentVariableEntry Entry { get; }
        public string Name => Entry.Name;
        public RegistryValueKindType ValueKind => Entry.ValueKind;
        public string DisplayValue => SensitiveVariablePolicy.MaskValue(Entry.Name, Entry.RawValue, ShowSensitiveValue);
        public bool ShowSensitiveValue { get; set; }

        public VariableDisplayItem(EnvironmentVariableEntry entry, bool showSensitiveValue)
        {
            Entry = entry;
            ShowSensitiveValue = showSensitiveValue;
        }
    }
}
