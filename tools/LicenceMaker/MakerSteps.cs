using System.Security.Cryptography;
using SchoolManager.Domain.Licence;
using SchoolManager.Domain.Students;

namespace SchoolManager.LicenceMaker;

/// <summary>What a step of the licence maker gave back: the words to show, and whether it worked.</summary>
public sealed record StepResult(bool Worked, string Text);

/// <summary>
/// The steps behind the licence maker window (TASK-080). The window only shows what these give
/// back, so the window and the command line make the same keys. Nothing here keeps, logs or
/// copies a private key, and no message holds a key except the one that is asked for.
/// </summary>
public static class MakerSteps
{
    /// <summary>The school name as the key will hold it, the same cleaning as <see cref="Maker.MakeKey"/>.</summary>
    public static string CleanName(string? schoolName) => TextCleaner.Clean(schoolName);

    /// <summary>Makes a licence key. <see cref="StepResult.Text"/> is the key when it worked.</summary>
    public static StepResult MakeKey(string? privateKeyFile, string? schoolName)
    {
        if (string.IsNullOrWhiteSpace(privateKeyFile))
        {
            return new(false, "Choose the private key file first.");
        }

        if (CleanName(schoolName).Length == 0)
        {
            return new(false, "Type the school name.");
        }

        if (!File.Exists(privateKeyFile))
        {
            return new(false, "That private key file was not found.");
        }

        try
        {
            return new(true, Maker.MakeKey(privateKeyFile, schoolName!));
        }
        catch (ArgumentException error) when (error.Message.Contains("outside the project", StringComparison.Ordinal))
        {
            return new(false, "Keep the private key outside the project folder.");
        }
        catch (Exception error) when (error is ArgumentException or CryptographicException or IOException
                                          or UnauthorizedAccessException or NotSupportedException)
        {
            return new(false, error is IOException or UnauthorizedAccessException
                ? "That file could not be read."
                : "That file is not a private key.");
        }
    }

    /// <summary>Makes a new key pair. <see cref="StepResult.Text"/> is the public key when it worked.</summary>
    public static StepResult NewKeyPair(string? privateKeyFile, bool understood)
    {
        if (!understood)
        {
            return new(false, "Tick \"I understand\" first.");
        }

        if (string.IsNullOrWhiteSpace(privateKeyFile))
        {
            return new(false, "Choose where to save the new private key first.");
        }

        if (File.Exists(privateKeyFile))
        {
            return new(false, "That file already exists. Choose a new file name, so no old key is lost.");
        }

        try
        {
            return new(true, Maker.NewKeys(privateKeyFile));
        }
        catch (ArgumentException error) when (error.Message.Contains("outside the project", StringComparison.Ordinal))
        {
            return new(false, "Keep the private key outside the project folder.");
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
                                          or NotSupportedException)
        {
            return new(false, "That file could not be written. Choose another place.");
        }
    }

    /// <summary>Where the window remembers the last private key file's path (the path only, never the key).</summary>
    public static string RememberFile(string? folder = null) =>
        Path.Combine(
            folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LicenceMaker"),
            "last-key-file.txt");

    /// <summary>Saves the path of the chosen private key file. A failure is ignored: this is only a convenience.</summary>
    public static void Remember(string privateKeyFile, string? folder = null)
    {
        try
        {
            var file = RememberFile(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, privateKeyFile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }

    /// <summary>The remembered path, or an empty text when there is none.</summary>
    public static string Recall(string? folder = null)
    {
        try
        {
            var file = RememberFile(folder);
            return File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "";
        }
    }
}
