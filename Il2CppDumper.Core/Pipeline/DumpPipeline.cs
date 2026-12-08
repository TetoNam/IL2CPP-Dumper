using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Il2CppDumper
{
    /// <param name="OutputDir">Absolute path ending with a directory separator (output writers concatenate file names).</param>
    public sealed record DumpOptions(string BinaryPath, string MetadataPath, string OutputDir, Config Config, IDumpPrompts Prompts);

    public sealed record DumpResult(bool Success, double MetadataVersion, double Il2CppVersion, string Error);

    /// <summary>Engine state after a successful <see cref="DumpPipeline.Load"/>.</summary>
    public sealed record LoadedGame(Metadata Metadata, Il2Cpp Il2Cpp, Il2CppExecutor Executor, string BinaryPath, string MetadataPath);

    /// <summary>Exactly one of <see cref="Game"/> and <see cref="Error"/> is set.</summary>
    public sealed record LoadResult(LoadedGame Game, string Error);

    public static class DumpPipeline
    {
        private const string NoAnswer = "ERROR: Manual input required but stdin is redirected.";

        /// <summary>Highest metadata version the reflection-based <see cref="Metadata"/> reader understands.</summary>
        public const int MaxSupportedMetadataVersion = 31;

        public static DumpResult Run(DumpOptions options)
        {
            var load = Load(options.BinaryPath, options.MetadataPath, options.Config, options.Prompts);
            if (load.Error != null)
            {
                return new DumpResult(false, 0, 0, load.Error);
            }
            var game = load.Game;
            try
            {
                WriteOutputs(game, options.OutputDir, options.Config);
                return new DumpResult(true, game.Metadata.Version, game.Il2Cpp.Version, null);
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
                return new DumpResult(false, game.Metadata.Version, game.Il2Cpp.Version, e.Message);
            }
        }

        /// <summary>
        /// Reads metadata and binary, finds the registrations and prepares the executor. Writes no files.
        /// Errors are printed (as before) and returned instead of thrown.
        /// </summary>
        public static LoadResult Load(string binaryPath, string metadataPath, Config config, IDumpPrompts prompts)
        {
            try
            {
                var error = Init(binaryPath, metadataPath, config, prompts, out var metadata, out var il2Cpp);
                if (error != null)
                {
                    return new LoadResult(null, error);
                }
                var executor = new Il2CppExecutor(metadata, il2Cpp);
                return new LoadResult(new LoadedGame(metadata, il2Cpp, executor, binaryPath, metadataPath), null);
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
                return new LoadResult(null, e.Message);
            }
        }

        /// <summary>
        /// One-line error for metadata newer than the reader supports; null for everything else,
        /// so older or malformed files keep the original <see cref="Metadata"/> errors.
        /// </summary>
        private static string CheckNewerVersion(byte[] metadataBytes)
        {
            if (metadataBytes.Length < 8 || BitConverter.ToUInt32(metadataBytes, 0) != MetadataProbe.Magic)
            {
                return null;
            }
            var version = BitConverter.ToInt32(metadataBytes, 4);
            if (version <= MaxSupportedMetadataVersion || version == MetadataV108Layout.Version)
            {
                return null;
            }
            try
            {
                var info = MetadataProbe.Probe(metadataBytes);
                return $"ERROR: Metadata version {version} ({info.Layout}, {info.Sections.Count} sections) is not supported yet.";
            }
            catch (InvalidDataException)
            {
                return $"ERROR: Metadata version {version} (unrecognized header layout) is not supported yet.";
            }
        }

        private static string Fail(string message)
        {
            Console.WriteLine(message);
            return message;
        }

        /// <returns>null on success, otherwise the error message (already printed).</returns>
        private static string Init(string binaryPath, string metadataPath, Config config, IDumpPrompts prompts, out Metadata metadata, out Il2Cpp il2Cpp)
        {
            il2Cpp = null;

            Console.WriteLine("Initializing metadata...");
            var metadataBytes = File.ReadAllBytes(metadataPath);
            metadata = null;
            var newerVersionError = CheckNewerVersion(metadataBytes);
            if (newerVersionError != null)
            {
                return Fail(newerVersionError);
            }
            metadata = new Metadata(new MemoryStream(metadataBytes));
            Console.WriteLine($"Metadata Version: {metadata.Version}");

            Console.WriteLine("Initializing il2cpp file...");
            var il2cppBytes = File.ReadAllBytes(binaryPath);
            var il2cppMagic = BitConverter.ToUInt32(il2cppBytes, 0);
            var il2CppMemory = new MemoryStream(il2cppBytes);
            switch (il2cppMagic)
            {
                default:
                    throw new NotSupportedException("ERROR: il2cpp file not supported.");
                case 0x6D736100:
                    var web = new WebAssembly(il2CppMemory);
                    il2Cpp = web.CreateMemory();
                    break;
                case 0x304F534E:
                    var nso = new NSO(il2CppMemory);
                    il2Cpp = nso.UnCompress();
                    break;
                case 0x905A4D: //PE
                    il2Cpp = new PE(il2CppMemory);
                    break;
                case 0x464c457f: //ELF
                    if (il2cppBytes[4] == 2) //ELF64
                    {
                        il2Cpp = new Elf64(il2CppMemory);
                    }
                    else
                    {
                        il2Cpp = new Elf(il2CppMemory);
                    }
                    break;
                case 0xCAFEBABE: //FAT Mach-O
                case 0xBEBAFECA:
                    var machofat = new MachoFat(new MemoryStream(il2cppBytes));
                    var choices = machofat.fats.Select(f => f.magic == 0xFEEDFACF ? "64bit" : "32bit").ToArray();
                    var index = prompts.AskFatIndex(choices);
                    if (index == null)
                    {
                        return Fail(NoAnswer);
                    }
                    var magic = machofat.fats[index.Value % 2].magic;
                    il2cppBytes = machofat.GetMacho(index.Value % 2);
                    il2CppMemory = new MemoryStream(il2cppBytes);
                    if (magic == 0xFEEDFACF)
                        goto case 0xFEEDFACF;
                    else
                        goto case 0xFEEDFACE;
                case 0xFEEDFACF: // 64bit Mach-O
                    il2Cpp = new Macho64(il2CppMemory);
                    break;
                case 0xFEEDFACE: // 32bit Mach-O
                    il2Cpp = new Macho(il2CppMemory);
                    break;
            }
            var version = config.ForceIl2CppVersion ? config.ForceVersion : metadata.Version;
            il2Cpp.SetProperties(version, metadata.metadataUsagesCount);
            Console.WriteLine($"Il2Cpp Version: {il2Cpp.Version}");
            if (config.ForceDump || il2Cpp.CheckDump())
            {
                if (il2Cpp is ElfBase elf)
                {
                    Console.WriteLine("Detected this may be a dump file.");
                    var dumpAddr = prompts.AskDumpAddress();
                    if (dumpAddr == null)
                    {
                        return Fail(NoAnswer);
                    }
                    if (dumpAddr.Value != 0)
                    {
                        il2Cpp.ImageBase = dumpAddr.Value;
                        il2Cpp.IsDumped = true;
                        if (!config.NoRedirectedPointer)
                        {
                            elf.Reload();
                        }
                    }
                }
                else
                {
                    il2Cpp.IsDumped = true;
                }
            }

            Console.WriteLine("Searching...");
            try
            {
                var flag = il2Cpp.PlusSearch(metadata.methodDefs.Count(x => x.methodIndex >= 0), metadata.typeDefs.Length, metadata.imageDefs.Length);
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    if (!flag && il2Cpp is PE)
                    {
                        Console.WriteLine("Use custom PE loader");
                        il2Cpp = PELoader.Load(binaryPath);
                        il2Cpp.SetProperties(version, metadata.metadataUsagesCount);
                        flag = il2Cpp.PlusSearch(metadata.methodDefs.Count(x => x.methodIndex >= 0), metadata.typeDefs.Length, metadata.imageDefs.Length);
                    }
                }
                if (!flag)
                {
                    flag = il2Cpp.Search();
                }
                if (!flag)
                {
                    flag = il2Cpp.SymbolSearch();
                }
                if (!flag)
                {
                    Console.WriteLine("ERROR: Can't use auto mode to process file, try manual mode.");
                    var registrations = prompts.AskRegistrations();
                    if (registrations == null)
                    {
                        return Fail(NoAnswer);
                    }
                    il2Cpp.Init(registrations.Value.CodeRegistration, registrations.Value.MetadataRegistration);
                }
                if (metadata.V108 != null)
                {
                    var v108Error = AttachV108Tables(metadata, il2Cpp);
                    if (v108Error != null)
                    {
                        return Fail(v108Error);
                    }
                }
                if (il2Cpp.Version >= 27 && il2Cpp.IsDumped)
                {
                    var typeDef = metadata.typeDefs[0];
                    var il2CppType = il2Cpp.types[typeDef.byvalTypeIndex];
                    metadata.ImageBase = il2CppType.data.typeHandle - metadata.header.typeDefinitionsOffset;
                }
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
                return Fail("ERROR: An error occurred while processing.");
            }
            return null;
        }

        /// <summary>v108 keeps generic method tables and RGCTX data in metadata; hand them to the binary model.</summary>
        /// <returns>null on success, otherwise an error: index widths disagree with the registration that was found.</returns>
        private static string AttachV108Tables(Metadata metadata, Il2Cpp il2Cpp)
        {
            var v = metadata.V108;
            var specsInMetadata = v[V108Section.MethodSpecsOnGenericType].Count + v[V108Section.GenericMethodSpecsOnType].Count + v[V108Section.MethodSpecs].Count > 0;
            var error = MetadataV108Layout.CheckBinaryCounts(v.Widths, il2Cpp.TypesCount, il2Cpp.GenericInstsCount, specsInMetadata);
            if (error != null)
            {
                return error;
            }
            var (specs, table) = metadata.ReadGenericMethodTablesV108(il2Cpp.GenericMethodPointersCount, il2Cpp.InvokerPointersCount);
            il2Cpp.InitGenericMethods(specs, table);
            il2Cpp.SetRgctxV108(metadata.BuildRgctxV108());
            return null;
        }

        /// <summary>Writes dump.cs, script.json/il2cpp.h/stringliteral.json and DummyDll as configured (same order and console output as before).
        /// <paramref name="prebuilt"/> reuses an earlier <see cref="StructGenerator.Build"/> result.</summary>
        /// <param name="outputDir">Absolute path ending with a directory separator.</param>
        public static void WriteOutputs(LoadedGame game, string outputDir, Config config, StructOutput prebuilt = null)
        {
            var executor = game.Executor;
            Console.WriteLine("Dumping...");
            var decompiler = new Il2CppDecompiler(executor);
            decompiler.Decompile(config, outputDir);
            Console.WriteLine("Done!");
            if (config.GenerateStruct)
            {
                Console.WriteLine("Generate struct...");
                StructGenerator.Write(prebuilt ?? new StructGenerator(executor).Build(), outputDir);
                Console.WriteLine("Done!");
            }
            if (config.GenerateDummyDll)
            {
                Console.WriteLine("Generate dummy dll...");
                DummyAssemblyExporter.Export(executor, outputDir, config.DummyDllAddToken);
                Console.WriteLine("Done!");
            }
        }
    }
}
