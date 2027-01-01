using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

/// <summary>
/// compat <any character>: does this Manosaba.dll fit the game files the simulator runs with? One build of the mod is used on the release and on the beta, so build
/// it once and run this with the files of the other version (STS2_GAME_DATA, BASELIB_DIR). Loads every type, looks up every member of the game the
/// mod refers to, and compiles every method; what is missing is listed. --built-against <sts2.dll the mod was compiled with>: also lists the enums
/// whose numbers differ. The compiler writes the number into the mod, so on the other version it means something else (Gallows, 12/22).
/// </summary>
static class CompatCheck
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static Dictionary<string, Dictionary<string, string>> Enums(string dll)
    {
        using var pe = new PEReader(File.OpenRead(dll));
        var md = pe.GetMetadataReader();
        var all = new Dictionary<string, Dictionary<string, string>>();
        foreach (var t in md.TypeDefinitions.Select(md.GetTypeDefinition))
        {
            if (t.BaseType.Kind != HandleKind.TypeReference || md.GetString(md.GetTypeReference((TypeReferenceHandle)t.BaseType).Name) != "Enum") continue;
            var values = new Dictionary<string, string>();
            foreach (var f in t.GetFields().Select(md.GetFieldDefinition))
                if (!f.GetDefaultValue().IsNil)
                {
                    var c = md.GetConstant(f.GetDefaultValue());
                    values[md.GetString(f.Name)] = Convert.ToHexString(md.GetBlobBytes(c.Value));
                }
            string outer = t.GetDeclaringType().IsNil ? "" : md.GetString(md.GetTypeDefinition(t.GetDeclaringType()).Name) + "+";
            all[md.GetString(t.Namespace) + "." + outer + md.GetString(t.Name)] = values;
        }
        return all;
    }

    public static int Run(string? builtAgainst)
    {
        var mod = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "Manosaba");
        var bad = new SortedSet<string>(StringComparer.Ordinal);
        Type[] types;
        try { types = mod.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            foreach (var x in e.LoaderExceptions) bad.Add("type: " + x?.Message);
            types = e.Types.Where(t => t != null).ToArray()!;
        }
        int members = 0, unresolved = 0, compiled = 0, generic = 0;
        using (var pe = new PEReader(File.OpenRead(mod.Location)))
        {
            var md = pe.GetMetadataReader();
            foreach (var h in md.MemberReferences)
            {
                members++;
                try { mod.ManifestModule.ResolveMember(MetadataTokens.GetToken(h)); }
                catch (Exception e) when (e is MissingMethodException or MissingFieldException or TypeLoadException or FileNotFoundException) { bad.Add("reference: " + e.Message); }
                catch { unresolved++; }   // inside a generic type: needs its arguments, the compiler below sees it
            }
        }
        foreach (var t in types)
            foreach (MethodBase m in t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All)))
            {
                if (m.IsAbstract || typeof(Delegate).IsAssignableFrom(t)) continue;
                if (t.ContainsGenericParameters || m.ContainsGenericParameters) { generic++; continue; }
                try { RuntimeHelpers.PrepareMethod(m.MethodHandle); compiled++; }
                catch (Exception e) { bad.Add($"method {t.FullName}.{m.Name}: {e.GetType().Name} {e.Message}"); }
            }
        if (builtAgainst != null)
        {
            Dictionary<string, Dictionary<string, string>> then = Enums(builtAgainst), now = Enums(typeof(MegaCrit.Sts2.Core.Models.CardModel).Assembly.Location);
            using var pe = new PEReader(File.OpenRead(mod.Location));
            var md = pe.GetMetadataReader();
            foreach (var name in md.TypeReferences.Select(h => md.GetTypeReference(h)).Select(r => md.GetString(r.Namespace) + "." + md.GetString(r.Name)).Distinct().Order())
                if (then.TryGetValue(name, out var a) && now.TryGetValue(name, out var b) && a.Where(x => b.GetValueOrDefault(x.Key) != x.Value).Select(x => x.Key).ToList() is { Count: > 0 } moved)
                    Console.WriteLine($"  ENUM {name}: other number for {string.Join(", ", moved)} -> check every use in the mod");
        }
        var game = typeof(MegaCrit.Sts2.Core.Models.CardModel).Assembly;
        Console.WriteLine($"mod {mod.Location}\ngame {game.Location}");
        Console.WriteLine($"{types.Length} types, {members} references ({unresolved} need type arguments), {compiled} methods compiled, {generic} generic ones not checked");
        foreach (var b in bad) Console.WriteLine("  MISSING " + b);
        Console.WriteLine(bad.Count == 0 ? "compat OK" : $"compat FAILED: {bad.Count}");
        return bad.Count;
    }
}
