using Diffodil.Comparison;
using Diffodil.Managed;

namespace Diffodil.Tests;

/// <summary>
/// Known edits of small classes. Each says whether the named member must be reported. The compiler's own names and
/// numbers change with many of them, so they guard the rules that fold generated code into its owner.
/// </summary>
public sealed class ControlledEditTests(ControlledEditTests.Builds builds)
    : IClassFixture<ControlledEditTests.Builds>
{
    /// <summary>Case and class name, member, whether it must be reported, and the class body before and after.</summary>
    public static TheoryData<string, string, bool, string, string> Edits { get; } =
        new()
        {
            {
                "BodyConst",
                "Hit",
                true,
                """public int Hit(int a){ return a*3+7; }""",
                """public int Hit(int a){ return a*3+8; }"""
            },
            {
                "SyncVarBit",
                "NetworkGold",
                false,
                """class SyncVarAttribute : Attribute {} [SyncVar] int Gold; public int NetworkGold { set { Set(value, 1L << 40); } } void Set(int a, long bit) {}""",
                """class SyncVarAttribute : Attribute {} [SyncVar] int Gold; public int NetworkGold { set { Set(value, 1L << 41); } } void Set(int a, long bit) {}"""
            },
            {
                "OtherBit",
                "NetworkGold",
                true,
                """int Gold; public int NetworkGold { set { Set(value, 1L << 40); } } void Set(int a, long bit) {}""",
                """int Gold; public int NetworkGold { set { Set(value, 1L << 41); } } void Set(int a, long bit) {}"""
            },
            {
                "FloatConst",
                "Hit",
                true,
                """public float Hit(float a){ return a*0.15f; }""",
                """public float Hit(float a){ return a*0.16f; }"""
            },
            {
                "FloatLastBit",
                "Hit",
                true,
                """public float Hit(float a){ return a*0.1f; }""",
                """public float Hit(float a){ return a*0.10000001f; }"""
            },
            {
                "ConstField",
                "Max",
                true,
                """public const int Max=5;""",
                """public const int Max=6;"""
            },
            {
                "ConstUser",
                "Use",
                true,
                """const int M=5; public int Use(int a){ return a+M; }""",
                """const int M=6; public int Use(int a){ return a+M; }"""
            },
            {
                "FieldDefault",
                "rate",
                true,
                """public float rate=0.5f; public int other=1;""",
                """public float rate=0.6f; public int other=1;"""
            },
            {
                "FieldDefaultNeighbour",
                "other",
                false,
                """public float rate=0.5f; public int other=1;""",
                """public float rate=0.6f; public int other=1;"""
            },
            {
                "StaticDefault",
                "Table",
                true,
                """public static readonly int[] Table={1,2,3,4,5};""",
                """public static readonly int[] Table={1,2,3,4,6};"""
            },
            {
                "TupleField",
                "pairs",
                true,
                """public List<(int a,string b)> pairs=new List<(int a,string b)>(4);""",
                """public List<(int a,string b)> pairs=new List<(int a,string b)>(8);"""
            },
            {
                "TupleMethod",
                "Pair",
                true,
                """public (int a,int b) Pair(int x){ return (x,1); }""",
                """public (int a,int b) Pair(int x){ return (x,2); }"""
            },
            {
                "AttributeArg",
                "speed",
                true,
                """[DefaultValue(10)] public int speed;""",
                """[DefaultValue(20)] public int speed;"""
            },
            {
                "AttributeAdded",
                "Run",
                true,
                """public void Run(){}""",
                """[Obsolete("x")] public void Run(){}"""
            },
            {
                "ParamDefault",
                "Do",
                true,
                """public int Do(int a=1){ return a; }""",
                """public int Do(int a=2){ return a; }"""
            },
            {
                "ParamDefaultCaller",
                "Call",
                true,
                """public int Do(int a=1){ return a; } public int Call(){ return Do(); }""",
                """public int Do(int a=2){ return a; } public int Call(){ return Do(); }"""
            },
            {
                "EnumInsert",
                "Late",
                true,
                """public enum K{ A, Late } """,
                """public enum K{ A, B, Late } """
            },
            {
                "EnumUser",
                "Use",
                true,
                """public enum K{ A, Late } public int Use(){ return Convert.ToInt32((object)K.Late); }""",
                """public enum K{ A, B, Late } public int Use(){ return Convert.ToInt32((object)K.Late); }"""
            },
            {
                "OverloadOther",
                "Dmg",
                true,
                """public int Dmg(int a){ return a+1; } public int Dmg(float a){ return (int)a+1; }""",
                """public int Dmg(int a){ return a+1; } public int Dmg(float a){ return (int)a+2; }"""
            },
            {
                "NestedSameName",
                "Tick",
                true,
                """public int Tick(){ return 1; } class In{ public int Tick(){ return 5; } }""",
                """public int Tick(){ return 1; } class In{ public int Tick(){ return 6; } }"""
            },
            {
                "Coroutine",
                "Co",
                true,
                """public IEnumerator Co(){ yield return 1; yield return 5; }""",
                """public IEnumerator Co(){ yield return 1; yield return 6; }"""
            },
            {
                "Async",
                "Go",
                true,
                """public async Task<int> Go(){ await Task.Delay(5); return 1; }""",
                """public async Task<int> Go(){ await Task.Delay(6); return 1; }"""
            },
            {
                "Lambda",
                "Sel",
                true,
                """public int Sel(List<int> l){ return l.Count(x=>x>5); }""",
                """public int Sel(List<int> l){ return l.Count(x=>x>6); }"""
            },
            {
                "Closure",
                "Sel",
                true,
                """public int Sel(List<int> l,int k){ return l.Count(x=>x*2>k); }""",
                """public int Sel(List<int> l,int k){ return l.Count(x=>x*3>k); }"""
            },
            {
                "FieldLambda",
                "F",
                true,
                """public Func<int,int> F=x=>x+1;""",
                """public Func<int,int> F=x=>x+2;"""
            },
            {
                "LocalFunction",
                "Out",
                true,
                """public int Out(int a){ return L(a)+L(2); int L(int q){ return q*q*5; } }""",
                """public int Out(int a){ return L(a)+L(2); int L(int q){ return q*q*6; } }"""
            },
            {
                "LambdaInsertedAbove",
                "Sel",
                false,
                """public int Sel(List<int> l,int k){ return l.Count(x=>x*2>k)+l.Count(x=>x>1); }""",
                """public int Aa(List<int> l,int z){ return l.Count(x=>x>7)+l.Count(x=>x<z); } public int Sel(List<int> l,int k){ return l.Count(x=>x*2>k)+l.Count(x=>x>1); }"""
            },
            {
                "IteratorInsertedAbove",
                "Co",
                false,
                """public IEnumerator Co(){ yield return 1; }""",
                """public IEnumerator Aa(){ yield return 2; } public IEnumerator Co(){ yield return 1; }"""
            },
            {
                "Reorder",
                "B1",
                false,
                """public int A1(){ return 1; } public int B1(){ return 2; }""",
                """public int B1(){ return 2; } public int A1(){ return 1; }"""
            },
            {
                "LocalRenamed",
                "Hit",
                false,
                """public int Hit(int a){ int foo=a*a; return foo*foo; }""",
                """public int Hit(int a){ int bar=a*a; return bar*bar; }"""
            },
            {
                "ParamRenamed",
                "Hit",
                true,
                """public int Hit(int a){ return a; }""",
                """public int Hit(int b){ return b; }"""
            },
            {
                "FieldTypeOfUsed",
                "Use",
                false,
                """public object T; public void Use(){ T=null; }""",
                """public string T; public void Use(){ T=null; }"""
            },
            {
                "Property",
                "P",
                true,
                """public int P{ get{ return 5; } }""",
                """public int P{ get{ return 6; } }"""
            },
            {
                "AutoPropertyDefault",
                "P",
                true,
                """public int P{ get; set; }=5;""",
                """public int P{ get; set; }=6;"""
            },
            {
                "SetterVisibility",
                "P",
                true,
                """public int P{ get; set; }""",
                """public int P{ get; private set; }"""
            },
            {
                "Visibility",
                "Hit",
                true,
                """public int Hit(){ return 1; }""",
                """private int Hit(){ return 1; }"""
            },
            {
                "CtorBody",
                ".ctor",
                true,
                """public int z; public CtorBody(){ z=5; Console.Write(1); }""",
                """public int z; public CtorBody(){ z=6; Console.Write(1); }"""
            },
            {
                "ExplicitInterface",
                "Dispose",
                true,
                """void IDisposable.Dispose(){ Console.Write(5); }""",
                """void IDisposable.Dispose(){ Console.Write(6); }"""
            },
            {
                "SwitchString",
                "Sw",
                true,
                """public int Sw(string s){ switch(s){case "a":return 1;case "b":return 2;case "c":return 3;case "d":return 4;case "e":return 5;case "f":return 6;case "g":return 7;} return 0; }""",
                """public int Sw(string s){ switch(s){case "a":return 1;case "b":return 2;case "c":return 3;case "d":return 4;case "e":return 5;case "f":return 6;case "g":return 8;} return 0; }"""
            },
            {
                "MultiLineString",
                "Text",
                true,
                """public string Text(){ return "one\ntwo"; }""",
                """public string Text(){ return "one\nthree"; }"""
            },
            {
                "GenericConstraint",
                "G",
                true,
                """public void G<T>() where T:class{}""",
                """public void G<T>() where T:struct{}"""
            },
        };

    [Theory]
    [MemberData(nameof(Edits))]
    public void ReportsExactlyTheChangedMember(
        string type,
        string member,
        bool expected,
        string before,
        string after
    )
    {
        Assert.NotEqual(before, after);
        bool reported = builds.Changes.Any(change =>
            (
                change.Key.Type == type
                || change.Key.Type.StartsWith(type + ".", StringComparison.Ordinal)
            ) && change.Member.Names.Contains(member, StringComparer.Ordinal)
        );
        Assert.Equal(expected, reported);
    }

    [Fact]
    public void ReportsNothingForTheSameBuild()
    {
        Assert.Empty(
            CodeComparer.Compare(builds.Old, builds.Old, (left, right) => left.Body == right.Body)
        );
    }

    public sealed class Builds : IDisposable
    {
        private readonly TestFolder _folder = new();

        public Builds()
        {
            Old = Read("old", row => (string)row[3]);
            New = Read("new", row => (string)row[4]);
            Changes = CodeComparer.Compare(Old, New, (left, right) => left.Body == right.Body);
        }

        internal MemberCatalog Old { get; }
        internal MemberCatalog New { get; }
        internal IReadOnlyList<MemberChange> Changes { get; }

        public void Dispose() => _folder.Dispose();

        private MemberCatalog Read(string folder, Func<object[], string> body)
        {
            const string usings =
                "using System; using System.Collections; using System.Collections.Generic; using System.ComponentModel; "
                + "using System.Linq; using System.Threading.Tasks;\n";
            var classes = Edits.Select(row =>
                $"public class {row[0]}{((string)row[0] == "ExplicitInterface" ? " : IDisposable" : "")} {{ {body(row!)} }}"
            );
            using MonoReader reader = new(
                _folder.Compile(folder, "Assembly-CSharp", usings + string.Join('\n', classes))
            );
            return new MemberCatalog([.. reader.ReadMembers()]);
        }
    }
}
