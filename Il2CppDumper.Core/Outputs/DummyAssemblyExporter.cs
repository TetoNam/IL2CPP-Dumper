using System.IO;

namespace Il2CppDumper
{
    public static class DummyAssemblyExporter
    {
        public static void Export(Il2CppExecutor il2CppExecutor, string outputDir, bool addToken)
        {
            // Absolute paths: changing the process current directory breaks concurrent dumps and the GUI.
            var dummyDir = Path.Combine(outputDir, "DummyDll");
            if (Directory.Exists(dummyDir))
                Directory.Delete(dummyDir, true);
            Directory.CreateDirectory(dummyDir);
            var dummy = new DummyAssemblyGenerator(il2CppExecutor, addToken);
            foreach (var assembly in dummy.Assemblies)
            {
                using var stream = new MemoryStream();
                assembly.Write(stream);
                File.WriteAllBytes(Path.Combine(dummyDir, assembly.MainModule.Name), stream.ToArray());
            }
        }
    }
}
