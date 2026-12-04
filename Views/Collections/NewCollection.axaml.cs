using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using LesserDashboardClient.ViewModels;
using LesserDashboardClient.ViewModels.Collections;
using LesserDashboardClient.Views;
using MsBox.Avalonia;
using SharedClientSide.ServerInteraction.Users.Graduate;
using SharedClientSide_AVALONIA.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LesserDashboardClient.Views.Collections;

public partial class NewCollection : UserControl
{
    private TextBox? _tbCollectionName;
    
    public NewCollection()
    {
        InitializeComponent();
        this.Loaded += NewCollection_Loaded;
        HookRecognitionVersionShortcut();
    }

    // Ctrl+Shift+Y mostra/esconde o seletor escondido do reconhecimento facial (1.0/2.0/3.0) nas configurações
    // avançadas. Escutado na janela (túnel), só com este formulário visível. Ver CollectionsViewModel.RecognitionVersion.cs.
    private TopLevel? _recognitionVersionTopLevel;

    private void HookRecognitionVersionShortcut()
    {
        AttachedToVisualTree += (_, _) =>
        {
            _recognitionVersionTopLevel = TopLevel.GetTopLevel(this);
            _recognitionVersionTopLevel?.AddHandler(KeyDownEvent, RecognitionVersionShortcut_KeyDown, RoutingStrategies.Tunnel);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _recognitionVersionTopLevel?.RemoveHandler(KeyDownEvent, RecognitionVersionShortcut_KeyDown);
            _recognitionVersionTopLevel = null;
        };
    }

    private void RecognitionVersionShortcut_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsEffectivelyVisible || DataContext is not CollectionsViewModel vm)
            return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            && (e.Key == Key.Y || e.PhysicalKey == PhysicalKey.Y))
        {
            vm.ToggleFormRecognitionVersionOption();
            e.Handled = true;
        }
    }

    private void NewCollection_Loaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _tbCollectionName = this.FindControl<TextBox>("tbCollectionName");
        
        // Sempre que a view de criação de coleção ficar visível, levar o scroll ao topo
        this.GetObservable(IsVisibleProperty).Subscribe(visible => { if (visible) ScrollToTop(); });
        if (IsVisible)
            ScrollToTop();
        
        if (_tbCollectionName != null)
            _tbCollectionName.TextChanged += TbCollectionName_TextChanged;
        
        if (DataContext is CollectionsViewModel vm)
        {
            vm.PropertyChanged += Vm_PropertyChanged;
        }
    }
    
    private void TbCollectionName_TextChanged(object? sender, Avalonia.Controls.TextChangedEventArgs e)
    {
        if (sender is not TextBox textBox)
            return;
        var original = textBox.Text ?? string.Empty;
        var sanitized = CollectionsViewModel.SanitizeClassCodeInput(original);
        if (sanitized == original)
            return;
        int caretIndex = textBox.CaretIndex;
        int removedBeforeCursor = original
            .Substring(0, Math.Min(caretIndex, original.Length))
            .Count(c => !CollectionsViewModel.IsClassCodeCharAllowed(c));
        textBox.Text = sanitized;
        textBox.CaretIndex = Math.Max(0, Math.Min(caretIndex - removedBeforeCursor, sanitized.Length));
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CollectionsViewModel.TbCollectionNameHasError))
        {
            UpdateTextBoxErrorState();
        }
    }

    private void ScrollToTop()
    {
        var sv = this.FindControl<ScrollViewer>("ScrollViewerNewCollection");
        sv?.ScrollToHome();
    }

    private void UpdateTextBoxErrorState()
    {
        if (_tbCollectionName == null || DataContext is not CollectionsViewModel vm)
            return;

        if (vm.TbCollectionNameHasError)
        {
            if (!_tbCollectionName.Classes.Contains("error"))
                _tbCollectionName.Classes.Add("error");
        }
        else
        {
            _tbCollectionName.Classes.Remove("error");
        }
    }

    private void TextBox_TextInput(object? sender, Avalonia.Input.TextInputEventArgs e)
    {
        if (DataContext is CollectionsViewModel vm && !string.IsNullOrEmpty(e.Text) && !vm.IsTextAllowed(e.Text))
            e.Handled = true;
    }
    private void Border_OnDragOver(object? sender, DragEventArgs e)
    {
        // Só permite arquivos
        if (e.Data.Contains(DataFormats.Files))
        {
            e.DragEffects = DragDropEffects.Copy;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void Border_OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is CollectionsViewModel vm)
        {
            if (e.Data.Contains(DataFormats.Files))
            {
                var files = e.Data.GetFileNames()?.ToList();

                if (files == null || files.Count == 0)
                {
                    var bbox = MessageBoxManager
                        .GetMessageBoxStandard("", "Não foi possível carregar o arquivo.");
                    await bbox.ShowWindowDialogAsync(MainWindow.instance);
                    return;
                }

                var firstFile = files.First();

                if (!string.Equals(Path.GetExtension(firstFile), ".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    var bbox = MessageBoxManager
                        .GetMessageBoxStandard("", "Por favor, selecione um arquivo Excel válido (.xlsx).");
                    await bbox.ShowWindowDialogAsync(MainWindow.instance);
                    return;
                }


                if (string.IsNullOrEmpty(vm.TbRecFolder))
                {
                    var bbox = MessageBoxManager
                        .GetMessageBoxStandard("", "A pasta de reconhecimentos especificada não existe.");
                    await bbox.ShowWindowDialogAsync(MainWindow.instance);
                    return;
                }

                var fileInfo = new FileInfo(firstFile);
                var importError = vm.UpdateGraduateDataFromFile(fileInfo);
                if (importError != null)
                {
                    var bbox = MessageBoxManager.GetMessageBoxStandard("Erro", importError);
                    await bbox.ShowWindowDialogAsync(MainWindow.instance);
                }
            }
        }
    }

    private async void OpenEventFolderDialog_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider == null)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Selecionar pasta de eventos"
        });

        var folder = folders.FirstOrDefault();
        if (folder != null && DataContext is CollectionsViewModel vm)
        {
            string selectedPath = folder.Path.LocalPath;

            // Pasta de nuvem (OneDrive ou Google Drive) não é aceita: o aviso pede para mover as fotos.
            var cloudCheck = CloudFolderGuard.CreateDefault().Check(selectedPath);
            if (!cloudCheck.IsSupported)
            {
                await GlobalAppStateViewModel.Instance.ShowUnsupportedPhotoFolderDialogAsync(cloudCheck);
                return;
            }
            
            // Combo apenas tratamento: exceção robusta — aceitar qualquer pasta existente (sem exigir nome 1.eventos/eventos/event)
            bool acceptFolder = vm.IsTreatmentOnlyCombo
                ? !string.IsNullOrWhiteSpace(selectedPath) && Directory.Exists(selectedPath)
                : IsValidEventFolder(selectedPath);

            if (acceptFolder)
            {
                vm.TbEventFolder = selectedPath;
            }
            else
            {
                var bbox = MessageBoxManager.GetMessageBoxStandard(
                    "Pasta inválida",
                    "A pasta selecionada não é uma pasta de eventos válida. Por favor, selecione uma pasta que contenha '1.eventos', 'eventos' ou 'event' no nome.",
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Error);
                await bbox.ShowWindowDialogAsync(MainWindow.instance);
            }
        }
    }

    private async void OpenRecFolderDialog_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider == null)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = "Selecionar pasta de reconhecimentos"
        });

        var folder = folders.FirstOrDefault();
        if (folder != null && DataContext is CollectionsViewModel vm)
        {
            string selectedPath = folder.Path.LocalPath;

            // Pasta de nuvem (OneDrive ou Google Drive) não é aceita: o aviso pede para mover as fotos.
            var cloudCheck = CloudFolderGuard.CreateDefault().Check(selectedPath);
            if (!cloudCheck.IsSupported)
            {
                await GlobalAppStateViewModel.Instance.ShowUnsupportedPhotoFolderDialogAsync(cloudCheck);
                return;
            }
            
            // Validar se a pasta é de reconhecimentos
            if (IsValidRecognitionFolder(selectedPath))
            {
                vm.TbRecFolder = selectedPath;
            }
            else
            {
                var bbox = MessageBoxManager.GetMessageBoxStandard(
                    "Pasta inválida",
                    "A pasta selecionada não é uma pasta de reconhecimentos válida. Por favor, selecione uma pasta que contenha '2.reconhecimentos', 'reconhecimentos', 'reco' ou 'id' no nome.",
                    MsBox.Avalonia.Enums.ButtonEnum.Ok,
                    MsBox.Avalonia.Enums.Icon.Error);
                await bbox.ShowWindowDialogAsync(MainWindow.instance);
            }
        }
    }

    private bool IsValidEventFolder(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
            return false;

        DirectoryInfo dir = new DirectoryInfo(folderPath);
        string dirName = dir.Name.ToLower();
        
        // Verificar se o nome da pasta contém indicadores de eventos
        if (dirName == "1.eventos" || 
            dirName.Contains("1.eventos_grande") || 
            dirName.Contains("event"))
        {
            return true;
        }

        // Verificar subpastas
        var subDirectories = dir.GetDirectories().ToList();
        if (subDirectories.Any(d => 
            d.Name.ToLower() == "1.eventos" || 
            d.Name.ToLower().Contains("1.eventos_grande") || 
            d.Name.ToLower().Contains("event")))
        {
            return true;
        }

        return false;
    }

    private bool IsValidRecognitionFolder(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
            return false;

        DirectoryInfo dir = new DirectoryInfo(folderPath);
        string dirName = dir.Name.ToLower();
        
        // Verificar se o nome da pasta contém indicadores de reconhecimentos
        if (dirName == "2.reconhecimentos" || 
            dirName.Contains("2.reconhecimentos_grande") || 
            dirName.Contains("reco") || 
            dirName.Contains("id") ||
            dirName.Contains("2.id"))
        {
            return true;
        }

        // Verificar subpastas
        var subDirectories = dir.GetDirectories().ToList();
        if (subDirectories.Any(d => 
            d.Name.ToLower() == "2.reconhecimentos" || 
            d.Name.ToLower().Contains("2.reconhecimentos_grande") || 
            d.Name.ToLower().Contains("reco") ||
            d.Name.ToLower().Contains("id") ||
            d.Name.ToLower().Contains("2.id")))
        {
            return true;
        }

        return false;
    }

    private async void NewId_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider == null)
            return;

        if (DataContext is not CollectionsViewModel vm)
            return;

        if (string.IsNullOrWhiteSpace(vm.TbRecFolder) || !Directory.Exists(vm.TbRecFolder))
        {
            var bbox = MessageBoxManager.GetMessageBoxStandard(
                "Pasta inválida",
                "Não foi possível localizar a pasta de reconhecimentos desta coleção neste computador.",
                MsBox.Avalonia.Enums.ButtonEnum.Ok,
                MsBox.Avalonia.Enums.Icon.Error);
            await bbox.ShowWindowDialogAsync(MainWindow.instance);
            return;
        }

        IStorageFolder? startFolder = null;
        try
        {
            // Em Avalonia 11, o StorageProvider geralmente expõe TryGetFolderFromPathAsync(string).
            startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(vm.TbRecFolder);
        }
        catch
        {
            // Se não suportar, apenas abre o picker sem pasta sugerida.
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            Title = "Selecionar novo(s) ID(s)",
            SuggestedStartLocation = startFolder,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("Imagens")
                {
                    Patterns = new List<string> { "*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp" }
                },
                FilePickerFileTypes.All
            }
        });

        if (files == null || files.Count == 0)
            return;

        var recRoot = vm.TbRecFolder.TrimEnd('\\', '/');
        int added = 0;

        foreach (var f in files)
        {
            var fullPath = f?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
                continue;

            string shortPath;
            if (fullPath.StartsWith(recRoot, StringComparison.OrdinalIgnoreCase))
                shortPath = fullPath.Substring(recRoot.Length).TrimStart('\\', '/');
            else
                shortPath = Path.GetFileName(fullPath);

            if (string.IsNullOrWhiteSpace(shortPath))
                continue;

            if (vm.GraduatesData.Any(g => g != null && string.Equals(g.ShortPath, shortPath, StringComparison.OrdinalIgnoreCase)))
                continue;

            vm.GraduatesData.Add(new GraduateByCPF
            {
                ShortPath = shortPath,
                Name = "",
                Blocked = false,
                BlockType = GraduateByCPF.BlockTypes.WATERMARK,
                GraduateCanViewAllPhotosFromThisClassCode = vm.CbEnablePhotoSales == true ? true : null
            });
            added++;
        }

        if (added > 0)
            vm.SortGraduatesDataAlphabeticallyForUi();
    }
}