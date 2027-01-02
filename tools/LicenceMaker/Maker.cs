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

    /// <summary>
    /// Returns a school's licence key: version 1 as before, or version 2 with a paid-until date when one is given (DEC-161).
    /// </summary>
    public static string MakeKey(string privateKeyFile, string schoolName, DateOnly? paidUntil = null)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(OutsideProject(privateKeyFile)));

        return paidUntil is { } date ? LicenceKey.Create(schoolName, date, key) : LicenceKey.Create(schoolName, key);
    }

    /// <summary>
    /// Reads the date typed after <c>--paid-until</c> as yyyy-mm-dd. A text that is not a date, or a date before 1 January 2020
    /// or after 6 June 2199, gives a plain message (as an <see cref="ArgumentException"/>) and no key.
    /// </summary>
    public static DateOnly ParsePaidUntil(string? text)
    {
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
        {
            throw new ArgumentException("The paid-until date must be written as yyyy-mm-dd, for example 2027-03-31.");
        }

        if (date < LicenceKey.FirstPaidUntil || date > LicenceKey.LastPaidUntil)
        {
            throw new ArgumentException("The paid-until date must be from 2020-01-01 to 2199-06-06.");
        }

        return date;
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
