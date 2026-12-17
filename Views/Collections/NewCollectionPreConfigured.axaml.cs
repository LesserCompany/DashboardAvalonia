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
using SharedClientSide_AVALONIA.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LesserDashboardClient.Views.Collections;

public partial class NewCollectionPreConfigured : UserControl
{
    private TextBox? _tbCollectionNamePreConfigured;
    
    public NewCollectionPreConfigured()
    {
        InitializeComponent();
        this.Loaded += NewCollectionPreConfigured_Loaded;
        HookRecognitionVersionShortcut();
    }

    // Ctrl+Shift+Y destrava/trava o seletor do reconhecimento facial (1.0/2.0/3.0) nas configurações avançadas. Escutado na
    // janela (túnel), só com este formulário visível. Ver CollectionsViewModel.RecognitionVersion.cs.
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
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && (e.Key == Key.Y || e.PhysicalKey == PhysicalKey.Y))
        {
            vm.ToggleFormRecognitionVersionLock();
            e.Handled = true;
        }
    }

    private void NewCollectionPreConfigured_Loaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _tbCollectionNamePreConfigured = this.FindControl<TextBox>("tbCollectionNamePreConfigured");
        
        // Sempre que a view de criação de coleção (combo) ficar visível, levar o scroll ao topo
        this.GetObservable(IsVisibleProperty).Subscribe(visible => { if (visible) ScrollToTop(); });
        if (IsVisible)
            ScrollToTop();
        
        if (_tbCollectionNamePreConfigured != null)
            _tbCollectionNamePreConfigured.TextChanged += TbCollectionName_TextChanged;
        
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
        var sv = this.FindControl<ScrollViewer>("ScrollViewerNewCollectionPreConfigured");
        sv?.ScrollToHome();
    }

    private void UpdateTextBoxErrorState()
    {
        if (_tbCollectionNamePreConfigured == null || DataContext is not CollectionsViewModel vm)
            return;

        if (vm.TbCollectionNameHasError)
        {
            if (!_tbCollectionNamePreConfigured.Classes.Contains("error"))
                _tbCollectionNamePreConfigured.Classes.Add("error");
        }
        else
        {
            _tbCollectionNamePreConfigured.Classes.Remove("error");
        }
    }

    private void TextBox_TextInput(object? sender, Avalonia.Input.TextInputEventArgs e)
    {
        if (DataContext is CollectionsViewModel vm && !string.IsNullOrEmpty(e.Text) && (!vm.IsTextAllowed(e.Text)
            || (vm.IsCreatingNewCollectionId && LesserDashboardClient.Helpers.NewCollectionClassCodeRules.HasForbiddenChar(e.Text))))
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


                if(string.IsNullOrEmpty(vm.TbRecFolder))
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
}