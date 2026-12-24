namespace Ferry.App.Copy;

/// <summary>Shows a folder to the person (File Explorer in the app, a fake in tests).</summary>
public interface IFolderOpener
{
    void OpenFolder(string folder);
}
