using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using RoninVitals.Services;

namespace RoninVitals.Modules;

/// <summary>The modules that loaded, and a plain-language line for each one that did not.</summary>
public sealed record ModuleLoadResult(IReadOnlyList<IFeatureModule> Modules, IReadOnlyList<string> Problems);

/// <summary>
/// Finds the optional module file next to the app and creates its modules. In a published release the module, and anything it needs from
/// that folder, must be signed by the app's own publisher, because the app runs as administrator and the folder is often one the user can write to.
/// Nothing here throws out to the caller.
/// </summary>
public static class ModuleLoader
{
    public const string ModuleFileName = "RoninVitals.Pro.dll";

    private static readonly object ResolveLock = new();
    private static readonly HashSet<string> ResolveFolders = new(StringComparer.OrdinalIgnoreCase);
    private static bool _resolverRegistered;
    private static Func<string, bool> _isTrusted = ModuleTrust.IsTrusted;

    /// <summary>Loads every module found in the module file inside <paramref name="folder"/>. An absent file is not a problem.</summary>
    public static ModuleLoadResult LoadFromFolder(string folder) => LoadFromFolder(folder, ModuleTrust.IsTrusted);

    internal static ModuleLoadResult LoadFromFolder(string folder, Func<string, bool> isTrusted)
    {
        try
        {
            var path = Path.Combine(folder, ModuleFileName);
            if (!File.Exists(path))
            {
                return Empty();
            }

            // Held from the check until the file is loaded, so it can't be swapped in between.
            using var held = FileGuard.TryHold(path);
            if (held is null || !isTrusted(path))
            {
                return new ModuleLoadResult([], ["The optional module file couldn't be confirmed as signed by the same publisher as this app, so it was not loaded."]);
            }

            _isTrusted = isTrusted;
            AddResolveFolder(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path)); // not Assembly.LoadFrom, which also loads unchecked neighbours
            var factories = assembly.GetExportedTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false }
                               && typeof(IFeatureModule).IsAssignableFrom(type)
                               && type.GetConstructor(Type.EmptyTypes) is not null)
                .Select(type => (Func<IFeatureModule>)(() => (IFeatureModule)Activator.CreateInstance(type)!))
                .ToList();
            return Create(factories);
        }
        catch (Exception)
        {
            return new ModuleLoadResult([], ["The optional module file could not be loaded, so it was skipped."]);
        }
    }

    /// <summary>Builds each module, skipping any that fail to construct or report themselves unavailable, and keeping factory order.</summary>
    internal static ModuleLoadResult Create(IEnumerable<Func<IFeatureModule>> factories)
    {
        var modules = new List<IFeatureModule>();
        var problems = new List<string>();
        foreach (var factory in factories)
        {
            try
            {
                var module = factory();
                if (module.IsAvailable)
                {
                    modules.Add(module);
                }
            }
            catch (Exception)
            {
                problems.Add("An optional module could not be started, so it was skipped.");
            }
        }
        return new ModuleLoadResult(modules, problems);
    }

    /// <summary>Initializes each module, dropping any that throw and keeping the rest.</summary>
    internal static ModuleLoadResult Initialize(IReadOnlyList<IFeatureModule> modules, ModuleContext context)
    {
        var kept = new List<IFeatureModule>();
        var problems = new List<string>();
        foreach (var module in modules)
        {
            try
            {
                module.Initialize(context);
                kept.Add(module);
            }
            catch (Exception)
            {
                problems.Add("An optional module failed to set itself up, so it was skipped.");
            }
        }
        return new ModuleLoadResult(kept, problems);
    }

    /// <summary>
    /// Gathers every module's cards in module order. A module whose cards cannot be read is skipped as a whole and
    /// recorded as a problem; a missing card list counts as empty and a missing card entry is ignored.
    /// </summary>
    internal static (IReadOnlyList<ModuleCard> Cards, IReadOnlyList<string> Problems) CollectCards(IReadOnlyList<IFeatureModule> modules)
    {
        var cards = new List<ModuleCard>();
        var problems = new List<string>();
        foreach (var module in modules)
        {
            try
            {
                var moduleCards = new List<ModuleCard>();
                var list = module.Cards;
                if (list is not null)
                {
                    foreach (var card in list)
                    {
                        if (card is not null)
                        {
                            moduleCards.Add(card);
                        }
                    }
                }
                cards.AddRange(moduleCards);
            }
            catch (Exception)
            {
                problems.Add("An optional module's cards could not be read, so they were skipped.");
            }
        }
        return (cards, problems);
    }

    private static ModuleLoadResult Empty()=> new([], []);

    private static void AddResolveFolder(string folder)
    {
        lock (ResolveLock)
        {
            ResolveFolders.Add(folder);
            if (_resolverRegistered)
            {
                return;
            }
            _resolverRegistered = true;
            AssemblyLoadContext.Default.Resolving += ResolveFromModuleFolder;
        }
    }

    /// <summary>Lets the module file's own dependencies load from the folder it sits in (managed dlls only, and only ones the trust rule accepts).</summary>
    private static Assembly? ResolveFromModuleFolder(AssemblyLoadContext context, AssemblyName name)
    {
        string[] folders;
        lock (ResolveLock)
        {
            folders = ResolveFolders.ToArray();
        }

        return ResolveFrom(folders, context, name, _isTrusted);
    }

    internal static Assembly? ResolveFrom(IEnumerable<string> folders, AssemblyLoadContext context, AssemblyName name, Func<string, bool> isTrusted)
    {
        foreach (var folder in folders)
        {
            var candidate = Path.Combine(folder, name.Name + ".dll");
            if (!File.Exists(candidate))
            {
                continue;
            }

            using var held = FileGuard.TryHold(candidate);
            if (held is null || !isTrusted(candidate))
            {
                Trace.TraceWarning($"{name.Name}.dll beside the app was not loaded because it isn't signed by the same publisher as the app.");
                continue;
            }

            try
            {
                return context.LoadFromAssemblyPath(candidate);
            }
            catch (Exception)
            {
                // Not a loadable managed assembly; let the next folder or the default failure handle it.
            }
        }

        return null;
    }
}
