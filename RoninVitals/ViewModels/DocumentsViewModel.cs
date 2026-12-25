using CommunityToolkit.Mvvm.ComponentModel;
using RoninVitals.Services;

namespace RoninVitals.ViewModels;

/// <summary>Pick a category to list its pages, then a page to read it.</summary>
public partial class DocumentsViewModel : ObservableObject
{
    public DocumentsViewModel()
    {
        Categories = Documents.All();
        SelectedCategory = Categories[0];
    }

    public IReadOnlyList<DocumentCategory> Categories { get; }

    [ObservableProperty] private DocumentCategory? _selectedCategory;

    [ObservableProperty] private Document? _selectedDocument;

    partial void OnSelectedCategoryChanged(DocumentCategory? value) => SelectedDocument = value?.Documents.FirstOrDefault();
}
