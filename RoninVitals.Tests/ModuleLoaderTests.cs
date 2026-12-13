using System.IO;
using System.Windows;
using RoninVitals.Modules;
using Xunit;

namespace RoninVitals.Tests;

public class ModuleLoaderTests
{
    private sealed class FakeModule : IFeatureModule
    {
        public bool Available { get; set; } = true;
        public bool ThrowOnAvailability { get; set; }
        public bool ThrowOnInitialize { get; set; }
        public bool ThrowOnCards { get; set; }
        public bool Initialized { get; private set; }

        public bool IsAvailable => ThrowOnAvailability ? throw new InvalidOperationException("broken") : Available;
        public IReadOnlyList<ModuleCard> CardList { get; set; } = [];
        public IReadOnlyList<ModuleCard> Cards => ThrowOnCards ? throw new InvalidOperationException("broken") : CardList;
        public ResourceDictionary? Resources { get; set; }

        public void Initialize(ModuleContext context)
        {
            if (ThrowOnInitialize)
            {
                throw new InvalidOperationException("broken");
            }
            Initialized = true;
        }
    }

    [Fact]
    public void LoadFromFolder_ReturnsNothing_WhenFileIsMissing()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var result = ModuleLoader.LoadFromFolder(folder);

            Assert.Empty(result.Modules);
            Assert.Empty(result.Problems);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void LoadFromFolder_RecordsOneProblem_WhenFileIsNotAnAssembly()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, ModuleLoader.ModuleFileName), "not a dll");

            var result = ModuleLoader.LoadFromFolder(folder);

            Assert.Empty(result.Modules);
            Assert.Single(result.Problems);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void LoadFromFolder_AModuleFileThatIsNotTrustedIsNeverLoaded()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, ModuleLoader.ModuleFileName), "not a dll");

            var result = ModuleLoader.LoadFromFolder(folder, _ => false);

            Assert.Empty(result.Modules);
            Assert.Contains("signed by the same publisher", Assert.Single(result.Problems));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void LoadFromFolder_ChecksTheTrustRuleAgainstTheModuleFile()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var modulePath = Path.Combine(folder, ModuleLoader.ModuleFileName);
            File.WriteAllText(modulePath, "not a dll");
            var asked = new List<string>();

            ModuleLoader.LoadFromFolder(folder, path => { asked.Add(path); return false; });

            Assert.Equal([modulePath], asked);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void LoadFromFolder_HoldsTheModuleFileWhileItIsChecked()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var modulePath = Path.Combine(folder, ModuleLoader.ModuleFileName);
            File.WriteAllText(modulePath, "not a dll");
            var couldBeChangedDuringCheck = true;

            ModuleLoader.LoadFromFolder(folder, path =>
            {
                try { File.AppendAllText(path, "swapped"); }
                catch (IOException) { couldBeChangedDuringCheck = false; }
                return false;
            });

            Assert.False(couldBeChangedDuringCheck);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // Any managed library will do as a stand-in for a module's dependency.
    private static string CopyOfSomeManagedLibraryInto(string folder, string newName)
    {
        var target = Path.Combine(folder, newName + ".dll");
        File.Copy(typeof(CommunityToolkit.Mvvm.ComponentModel.ObservableObject).Assembly.Location, target);
        return target;
    }

    [Fact]
    public void ResolveFrom_AnUntrustedDependencyIsNotLoaded()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var context = new System.Runtime.Loader.AssemblyLoadContext("untrusted-dependency", isCollectible: true);
        try
        {
            CopyOfSomeManagedLibraryInto(folder, "SomeDependency");

            var loaded = ModuleLoader.ResolveFrom([folder], context, new System.Reflection.AssemblyName("SomeDependency"), _ => false);

            Assert.Null(loaded);
        }
        finally
        {
            context.Unload();
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void ResolveFrom_ATrustedDependencyIsLoadedFromTheFolder()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var context = new System.Runtime.Loader.AssemblyLoadContext("trusted-dependency", isCollectible: true);
        try
        {
            var path = CopyOfSomeManagedLibraryInto(folder, "SomeDependency");
            var asked = new List<string>();

            var loaded = ModuleLoader.ResolveFrom([folder], context, new System.Reflection.AssemblyName("SomeDependency"), candidate => { asked.Add(candidate); return true; });

            Assert.NotNull(loaded);
            Assert.Equal([path], asked);
        }
        finally
        {
            context.Unload();
            try { Directory.Delete(folder, true); } catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { /* a loaded library stays locked until the context is collected */ }
        }
    }

    [Fact]
    public void ResolveFrom_AFolderWithoutTheFileLoadsNothingAndAsksNoOne()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var context = new System.Runtime.Loader.AssemblyLoadContext("empty-folder", isCollectible: true);
        try
        {
            var loaded = ModuleLoader.ResolveFrom([folder], context, new System.Reflection.AssemblyName("Missing"), _ => throw new InvalidOperationException("nothing to check"));

            Assert.Null(loaded);
        }
        finally
        {
            context.Unload();
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Create_KeepsFactoryOrder()
    {
        var first = new FakeModule();
        var second = new FakeModule();

        var result = ModuleLoader.Create([() => first, () => second]);

        Assert.Equal(new IFeatureModule[] { first, second }, result.Modules);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Create_SkipsAModuleWhoseConstructorThrows()
    {
        var result = ModuleLoader.Create([
            () => throw new InvalidOperationException("broken"),
            () => new FakeModule()]);

        Assert.Single(result.Modules);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void Create_DropsModulesThatAreNotAvailable()
    {
        var result = ModuleLoader.Create([() => new FakeModule { Available = false }]);

        Assert.Empty(result.Modules);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Create_DropsAModuleWhoseAvailabilityThrows_AndRecordsAProblem()
    {
        var kept = new FakeModule();

        var result = ModuleLoader.Create([() => new FakeModule { ThrowOnAvailability = true }, () => kept]);

        Assert.Equal(new IFeatureModule[] { kept }, result.Modules);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void Initialize_DropsAModuleThatThrows_AndKeepsTheOthers()
    {
        var good = new FakeModule();
        var bad = new FakeModule { ThrowOnInitialize = true };
        var context = new ModuleContext { NavigateHome = () => { } };

        var result = ModuleLoader.Initialize([bad, good], context);

        Assert.Equal(new IFeatureModule[] { good }, result.Modules);
        Assert.Single(result.Problems);
        Assert.True(good.Initialized);
    }

    private static ModuleCard Card(string title) => new(title, "Subtitle", "M0,0", () => new object());

    [Fact]
    public void CollectCards_KeepsOrderAcrossModules()
    {
        var a = Card("A");
        var b = Card("B");
        var c = Card("C");

        var result = ModuleLoader.CollectCards([new FakeModule { CardList = [a, b] }, new FakeModule { CardList = [c] }]);

        Assert.Equal(new[] { a, b, c }, result.Cards);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void CollectCards_SkipsAModuleWhoseCardsGetterThrows_AndKeepsTheOthers()
    {
        var a = Card("A");
        var c = Card("C");

        var result = ModuleLoader.CollectCards(
        [
            new FakeModule { CardList = [a] },
            new FakeModule { ThrowOnCards = true },
            new FakeModule { CardList = [c] },
        ]);

        Assert.Equal(new[] { a, c }, result.Cards);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void CollectCards_TreatsNullCardsAsEmpty()
    {
        var a = Card("A");

        var result = ModuleLoader.CollectCards([new FakeModule { CardList = null! }, new FakeModule { CardList = [a] }]);

        Assert.Equal(new[] { a }, result.Cards);
    }

    [Fact]
    public void CollectCards_SkipsNullCardEntries()
    {
        var a = Card("A");
        var b = Card("B");

        var result = ModuleLoader.CollectCards([new FakeModule { CardList = [a, null!, b] }]);

        Assert.Equal(new[] { a, b }, result.Cards);
    }
}
