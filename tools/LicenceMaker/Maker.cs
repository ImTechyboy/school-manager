using System.Security.Cryptography;
using SchoolManager.Domain.Licence;

namespace SchoolManager.LicenceMaker;

/// <summary>Reads and creates the private key, which must stay outside the project.</summary>
public static class Maker
{
    /// <summary>
    /// Writes a new private key to a new file and returns the public key to put in the app. It
    /// never replaces an existing file, because keys already sold depend on the old one.
    /// </summary>
    public static string NewKeys(string privateKeyFile)
    {
        var path = OutsideProject(privateKeyFile);

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using (var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write)))
        {
            writer.Write(key.ExportPkcs8PrivateKeyPem());
        }

        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Returns a school's licence key.</summary>
    public static string MakeKey(string privateKeyFile, string schoolName)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(OutsideProject(privateKeyFile)));

        return LicenceKey.Create(schoolName, key);
    }

    private static string OutsideProject(string file)
    {
        var path = Path.GetFullPath(file);

        for (var folder = Directory.GetParent(path); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "SchoolManager.sln")))
            {
                throw new ArgumentException("Keep the private key outside the project folder.");
            }
        }

        return path;
    }
}
