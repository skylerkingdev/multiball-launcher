using System.Text.Json;
using Multiball.Core;

// Release signing, run by tools\Release.ps1:
//   multiball-sign key DIR [--existing]                 print DIR's public key; create a key pair first if missing
//                                                       (unless --existing: then a missing key is an error)
//   multiball-sign sign DIR ZIP VERSION OUT.json [NOTES.txt]
//                                                       sign ZIP as VERSION with DIR's private key
// The private key (keys\update-signing.pem) is never committed. Without it no further update can be signed, and every
// cabinet needs one manual install of a build carrying a new key: keep a backup of it somewhere safe.
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
switch (args)
{
    case ["key", var dir, .. var rest]:
    {
        Directory.CreateDirectory(dir);
        var (priv, pub) = (Path.Combine(dir, "update-signing.pem"), Path.Combine(dir, "update-signing.pub"));
        if (!File.Exists(priv))
        {
            if (rest.Contains("--existing"))
            {
                Console.Error.WriteLine($"no release signing key in {dir} (update-signing.pem): refusing to create a new one");
                return 2;
            }
            var (pem, publicKey) = UpdateSigning.NewKey();
            File.WriteAllText(priv, pem);
            File.WriteAllText(pub, publicKey);
            Console.Error.WriteLine($"new release signing key created in {dir}: back up update-signing.pem and keep it private");
        }
        if (!File.Exists(pub)) File.WriteAllText(pub, UpdateSigning.PublicKeyOf(File.ReadAllText(priv)));
        Console.Write(File.ReadAllText(pub).Trim());
        return 0;
    }
    case ["sign", var dir, var zip, var version, var output, .. var notesFile]:
    {
        var notes = notesFile is [var n] && File.Exists(n)
            ? File.ReadAllLines(n).Select(l => l.Trim()).Where(l => l.Length > 0).ToList() : new List<string>();
        var manifest = UpdateSigning.Sign(File.ReadAllText(Path.Combine(dir, "update-signing.pem")), version,
            Path.GetFileName(zip), new FileInfo(zip).Length, UpdateSigning.Sha256Of(zip), notes);
        if (!UpdateSigning.Verify(manifest, File.ReadAllText(Path.Combine(dir, "update-signing.pub")).Trim()))
            throw new InvalidOperationException("signature does not verify with the public key");
        if (!UpdateSigning.Verify(manifest))
            throw new InvalidOperationException("signature does not verify with the public key built into Multiball (UpdateSigning.PublicKey)");
        File.WriteAllText(output, JsonSerializer.Serialize(manifest, json));
        return 0;
    }
    default:
        Console.Error.WriteLine("usage: multiball-sign key DIR [--existing] | sign DIR ZIP VERSION OUT.json [NOTES.txt]");
        return 1;
}
