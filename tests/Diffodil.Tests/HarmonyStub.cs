namespace Diffodil.Tests;

/// <summary>The parts of Harmony that a patch class needs to compile.</summary>
internal static class HarmonyStub
{
    public const string Source = """
        using System;
        using System.Reflection;
        namespace HarmonyLib
        {
            public enum MethodType { Normal, Getter, Setter, Constructor, StaticConstructor, Enumerator, Async }
            public enum ArgumentType { Normal, Ref, Out, Pointer }
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
            public class HarmonyPatch : Attribute
            {
                public HarmonyPatch() { }
                public HarmonyPatch(Type declaringType) { }
                public HarmonyPatch(Type declaringType, string methodName) { }
                public HarmonyPatch(Type declaringType, string methodName, params Type[] argumentTypes) { }
                public HarmonyPatch(Type declaringType, string methodName, Type[] argumentTypes, ArgumentType[] argumentVariations) { }
                public HarmonyPatch(string methodName) { }
                public HarmonyPatch(string methodName, params Type[] argumentTypes) { }
                public HarmonyPatch(string methodName, MethodType methodType) { }
                public HarmonyPatch(MethodType methodType) { }
                public HarmonyPatch(Type declaringType, MethodType methodType) { }
                public HarmonyPatch(Type declaringType, MethodType methodType, params Type[] argumentTypes) { }
            }
            public enum ArgumentMode { Default, Original }
            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Parameter, AllowMultiple = true)]
            public class HarmonyArgument : Attribute
            {
                public HarmonyArgument(string originalName) { }
                public HarmonyArgument(string originalName, ArgumentMode mode) { }
                public HarmonyArgument(int index) { }
                public HarmonyArgument(string originalName, string newName) { }
                public HarmonyArgument(int index, string name) { }
            }
            public class HarmonyPrefix : Attribute { }
            public class HarmonyPostfix : Attribute { }
            public class HarmonyTranspiler : Attribute { }
            public class HarmonyTargetMethods : Attribute { }
            public static class AccessTools
            {
                public static FieldInfo Field(Type type, string name) => null;
                public static MethodInfo Method(Type type, string name, Type[] parameters = null, Type[] generics = null) => null;
                public static MethodInfo Method(string typeColonName, Type[] parameters = null, Type[] generics = null) => null;
                public static FieldInfo Field(string typeColonName) => null;
                public static MethodInfo PropertyGetter(string typeColonName) => null;
                public delegate ref F FieldRef<in T, F>(T instance = default);
                public static FieldRef<T, F> FieldRefAccess<T, F>(string fieldName) => null;
                public static ref F FieldRefAccess<T, F>(T instance, string fieldName) => throw null;
                public static FieldRef<object, F> FieldRefAccess<F>(string typeColonName) => null;
            }
            public class CodeInstruction
            {
                public static CodeInstruction Call(string typeColonMethodname, Type[] parameters = null, Type[] generics = null) => null;
                public static CodeInstruction LoadField(Type type, string name, bool useAddress = false) => null;
            }
            public class Traverse
            {
                public static Traverse Create(object root) => null;
                public Traverse Field(string name) => null;
                public T GetValue<T>() => default(T);
            }
        }
        """;
}
