namespace Vora.Application.Libraries.ViewModels;

public class SharedFolderVM
{
    public Guid LibraryId { get; set; }
    public string LibraryName { get; set; } = string.Empty;
    public string LibraryType { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public string OtherFolderPath { get; set; } = string.Empty;
    public FolderOverlap Overlap { get; set; }
}
