using System.Security.Cryptography;
using System.Text;
using SchoolManager.LicenceMaker;

Console.OutputEncoding = Encoding.UTF8;

try
{
    switch (args)
    {
        case ["new-keys", var file]:
            var publicKey = Maker.NewKeys(file);
            Console.WriteLine("Private key saved. Keep a safe copy of that file and never share it.");
            Console.WriteLine("Public key, for the app:");
            Console.WriteLine(publicKey);
            return 0;

        case ["make", var file, var schoolName]:
            var licenceKey = Maker.MakeKey(file, schoolName);
            Console.WriteLine($"Licence key for {schoolName}:");
            Console.WriteLine(licenceKey);
            return 0;

        default:
            Console.WriteLine("LicenceMaker new-keys <private key file>");
            Console.WriteLine("LicenceMaker make <private key file> \"<school name>\"");
            return 1;
    }
}
catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or CryptographicException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
