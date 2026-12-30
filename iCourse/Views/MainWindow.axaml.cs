using Avalonia.Controls;
using iCourse.Services;
using iCourse.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Specialized;
using System.IO;
using System.Threading.Tasks;

namespace iCourse.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? subscribedViewModel;

    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) => await ShowDisclaimerWindowAsync();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(DataContext, subscribedViewModel))
        {
            return;
        }

        if (subscribedViewModel is not null)
        {
            subscribedViewModel.SelectionLogs.CollectionChanged -= OnSelectionLogsChanged;
            subscribedViewModel = null;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            subscribedViewModel = viewModel;
            viewModel.SelectionLogs.CollectionChanged += OnSelectionLogsChanged;
        }
    }

    private void OnSelectionLogsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            SelectionLogScroll.ScrollToEnd();
        }
    }

    private async Task ShowDisclaimerWindowAsync()
    {
        var paths = App.ServiceProvider.GetRequiredService<IAppPaths>();
        if (File.Exists(paths.NoShowDisclaimerFilePath))
        {
            return;
        }

        var viewModel = ActivatorUtilities.CreateInstance<DisclaimerViewModel>(App.ServiceProvider);
        var window = new DisclaimerWindow { DataContext = viewModel };
        var agreed = await window.ShowDialog<bool>(this);
        if (!agreed)
        {
            App.ServiceProvider.GetRequiredService<IAppLifetime>().Shutdown();
        }
    }
}
