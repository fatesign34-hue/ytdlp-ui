namespace IDM_UltraV3Pro.Services.Dependencies;

internal static class PortableExecutableInspector
{
    private const ushort DosSignature = 0x5A4D;
    private const uint PeSignature = 0x00004550;
    private const ushort MachineAmd64 = 0x8664;

    public static bool IsX64(string executablePath)
    {
        using FileStream stream = new(
            executablePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        using BinaryReader reader = new(stream);

        if (reader.ReadUInt16() != DosSignature)
        {
            return false;
        }

        stream.Position = 0x3C;
        int peOffset = reader.ReadInt32();
        if (peOffset < 0x40 || peOffset > stream.Length - 6)
        {
            return false;
        }

        stream.Position = peOffset;
        return reader.ReadUInt32() == PeSignature && reader.ReadUInt16() == MachineAmd64;
    }
}
