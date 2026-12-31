#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimDeathrun.Core;
using Xunit;

namespace ValheimDeathrun.Tests
{
    public class HookCheckTests
    {
        private sealed class HarmonyPatchSpec
        {
            public TypeReference? DeclaringType { get; set; }
            public string? DeclaringTypeName { get; set; }
            public string? MethodName { get; set; }
            public int? MethodType { get; set; } // 0=Normal, 1=Getter, 2=Setter, 3=Constructor, 4=StaticConstructor, 5=Enumerator, 6=Async
            public TypeReference[]? ArgumentTypes { get; set; }
            public int[]? ArgumentVariations { get; set; } // 0=Normal, 1=Ref, 2=Out, 3=Pointer

            public HarmonyPatchSpec Clone() => new HarmonyPatchSpec
            {
                DeclaringType = DeclaringType,
                DeclaringTypeName = DeclaringTypeName,
                MethodName = MethodName,
                MethodType = MethodType,
                ArgumentTypes = ArgumentTypes,
                ArgumentVariations = ArgumentVariations
            };

            public void MergeFrom(HarmonyPatchSpec other)
            {
                if (other.DeclaringType != null) DeclaringType = other.DeclaringType;
                if (!string.IsNullOrEmpty(other.DeclaringTypeName)) DeclaringTypeName = other.DeclaringTypeName;
                if (!string.IsNullOrEmpty(other.MethodName)) MethodName = other.MethodName;
                if (other.MethodType.HasValue) MethodType = other.MethodType;
                if (other.ArgumentTypes != null) ArgumentTypes = other.ArgumentTypes;
                if (other.ArgumentVariations != null) ArgumentVariations = other.ArgumentVariations;
            }
        }

        private sealed class ValheimAssemblyResolver : BaseAssemblyResolver
        {
            private readonly DefaultAssemblyResolver _inner = new DefaultAssemblyResolver();
            private readonly Dictionary<string, AssemblyDefinition> _cache = new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);
            private readonly string[] _searchDirs;

            public ValheimAssemblyResolver(params string[] searchDirs)
            {
                _searchDirs = searchDirs
                    .Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var dir in _searchDirs)
                {
                    _inner.AddSearchDirectory(dir);
                }
            }

            public override AssemblyDefinition Resolve(AssemblyNameReference name)
            {
                return Resolve(name, new ReaderParameters { AssemblyResolver = this, ReadSymbols = false });
            }

            public override AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
            {
                if (_cache.TryGetValue(name.Name, out var cached))
                {
                    return cached;
                }

                foreach (var dir in _searchDirs)
                {
                    var candidate = Path.Combine(dir, name.Name + ".dll");
                    if (File.Exists(candidate))
                    {
                        var rp = new ReaderParameters
                        {
                            AssemblyResolver = this,
                            ReadSymbols = false
                        };
                        var asm = AssemblyDefinition.ReadAssembly(candidate, rp);
                        _cache[name.Name] = asm;
                        return asm;
                    }
                }

                var resolved = _inner.Resolve(name, parameters);
                if (resolved != null)
                {
                    _cache[name.Name] = resolved;
                }
                return resolved!;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    foreach (var asm in _cache.Values)
                    {
                        asm.Dispose();
                    }
                    _cache.Clear();
                    _inner.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        // 1. Every [HarmonyPatch] type/method in ValheimDeathrun.dll resolves to an exact method + parameter signature in Managed/*.dll
        [Fact]
        public void AllHarmonyPatches_ResolveToExactValheim10Signatures()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            var readerParams = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, readerParams);

            var errors = new List<string>();
            int verifiedPatches = 0;

            foreach (var type in CollectAllTypes(modAssembly.MainModule))
            {
                bool hasDynamicTargetMethod = type.Methods.Any(m =>
                    HasAttribute(m, "HarmonyLib.HarmonyTargetMethod") ||
                    HasAttribute(m, "HarmonyLib.HarmonyTargetMethods"));

                var classPatchAttrs = GetHarmonyPatchSpecs(type.CustomAttributes);
                bool classHasPatchAttr = classPatchAttrs.Count > 0;
                HarmonyPatchSpec? classMerged = MergeSpecs(classPatchAttrs);
                bool hasNestedPatchType = type.NestedTypes.Any(nt => GetHarmonyPatchSpecs(nt.CustomAttributes).Count > 0);
                int handlerMethodCount = 0;

                foreach (var method in type.Methods)
                {
                    bool hasExplicitPrefixAttr = HasAttribute(method, "HarmonyLib.HarmonyPrefix");
                    bool hasExplicitPostfixAttr = HasAttribute(method, "HarmonyLib.HarmonyPostfix");
                    bool hasExplicitFinalizerAttr = HasAttribute(method, "HarmonyLib.HarmonyFinalizer");
                    bool hasExplicitTranspilerAttr = HasAttribute(method, "HarmonyLib.HarmonyTranspiler");

                    bool isPrefix = hasExplicitPrefixAttr || (classHasPatchAttr && method.Name == "Prefix");
                    bool isPostfix = hasExplicitPostfixAttr || (classHasPatchAttr && method.Name == "Postfix");
                    bool isFinalizer = hasExplicitFinalizerAttr || (classHasPatchAttr && method.Name == "Finalizer");
                    bool isTranspiler = hasExplicitTranspilerAttr || (classHasPatchAttr && method.Name == "Transpiler");
                    bool isReversePatch = HasAttribute(method, "HarmonyLib.HarmonyReversePatch");

                    var methodPatchAttrs = GetHarmonyPatchSpecs(method.CustomAttributes);

                    if ((hasExplicitPrefixAttr || hasExplicitPostfixAttr || hasExplicitFinalizerAttr || hasExplicitTranspilerAttr || methodPatchAttrs.Count > 0) &&
                        !classHasPatchAttr)
                    {
                        errors.Add($"{type.FullName}.{method.Name}: Harmony handler/patch attribute declared on method inside type lacking class-level [HarmonyPatch] (Harmony.PatchAll would silently skip it).");
                    }

                    if (!isPrefix && !isPostfix && !isFinalizer && !isTranspiler && !isReversePatch && methodPatchAttrs.Count == 0)
                    {
                        continue;
                    }

                    if (isPrefix || isPostfix || isFinalizer || isTranspiler || isReversePatch)
                    {
                        handlerMethodCount++;
                    }

                    if (hasDynamicTargetMethod && methodPatchAttrs.Count == 0)
                    {
                        continue;
                    }

                    var effectiveSpec = classMerged?.Clone() ?? new HarmonyPatchSpec();
                    var methodMerged = MergeSpecs(methodPatchAttrs);
                    if (methodMerged != null)
                    {
                        effectiveSpec.MergeFrom(methodMerged);
                    }

                    if (effectiveSpec.DeclaringType == null && string.IsNullOrEmpty(effectiveSpec.DeclaringTypeName))
                    {
                        if (isPrefix || isPostfix || isFinalizer || isTranspiler)
                        {
                            errors.Add($"{type.FullName}.{method.Name}: Harmony handler has no target DeclaringType.");
                        }
                        continue;
                    }

                    TypeDefinition? targetType = ResolveTargetType(effectiveSpec, managedDir, resolver, errors, $"{type.FullName}.{method.Name}");
                    if (targetType == null)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(effectiveSpec.MethodName) &&
                        effectiveSpec.MethodType is null or 0 &&
                        !isPrefix && !isPostfix && !isFinalizer && !isTranspiler && !isReversePatch)
                    {
                        continue;
                    }

                    var targetMethod = ResolveTargetMethod(targetType, effectiveSpec, errors, $"{type.FullName}.{method.Name}");
                    if (targetMethod == null)
                    {
                        continue;
                    }

                    verifiedPatches++;

                    if (isPrefix || isPostfix || isFinalizer)
                    {
                        ValidateHandlerSignature(
                            method,
                            targetType,
                            targetMethod,
                            isPrefix,
                            isPostfix,
                            isFinalizer,
                            errors);
                    }
                    else if (isTranspiler)
                    {
                        ValidateTranspilerSignature(method, errors);
                    }
                }

                if (classHasPatchAttr && !hasNestedPatchType && handlerMethodCount == 0)
                {
                    errors.Add($"{type.FullName}: Type has class-level [HarmonyPatch] but defines zero Harmony handler methods.");
                }

                if (classHasPatchAttr && !hasDynamicTargetMethod && classMerged != null &&
                    (!string.IsNullOrEmpty(classMerged.MethodName) || (classMerged.MethodType.HasValue && (classMerged.MethodType == 3 || classMerged.MethodType == 4))))
                {
                    var targetType = ResolveTargetType(classMerged, managedDir, resolver, errors, type.FullName);
                    if (targetType != null)
                    {
                        ResolveTargetMethod(targetType, classMerged, errors, type.FullName);
                    }
                }
            }

            Assert.True(verifiedPatches > 0, "Expected at least one [HarmonyPatch] target in ValheimDeathrun.dll.");
            Assert.True(errors.Count == 0, "Harmony patch verification failed:\n" + string.Join("\n", errors));
        }

        // 2. Every assembly_* and UnityEngine* TypeReference, MethodReference, and FieldReference across ALL CIL instructions resolves cleanly
        [Fact]
        public void AllCilGameAssemblyReferences_ResolveInManagedDir()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            var readerParams = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, readerParams);

            var errors = new List<string>();
            var checkedSet = new HashSet<string>(StringComparer.Ordinal);

            foreach (var type in CollectAllTypes(modAssembly.MainModule))
            {
                string typeContext = type.FullName;

                if (type.BaseType != null)
                {
                    VerifyTypeReference(type.BaseType, $"{typeContext} (BaseType)", errors, checkedSet);
                }

                foreach (var iface in type.Interfaces)
                {
                    VerifyTypeReference(iface.InterfaceType, $"{typeContext} (Interface)", errors, checkedSet);
                }

                foreach (var field in type.Fields)
                {
                    VerifyTypeReference(field.FieldType, $"{typeContext}.{field.Name} (Field)", errors, checkedSet);
                }

                foreach (var prop in type.Properties)
                {
                    VerifyTypeReference(prop.PropertyType, $"{typeContext}.{prop.Name} (Property)", errors, checkedSet);
                }

                foreach (var method in type.Methods)
                {
                    string methodContext = $"{type.FullName}.{method.Name}";
                    VerifyTypeReference(method.ReturnType, $"{methodContext} (ReturnType)", errors, checkedSet);

                    foreach (var param in method.Parameters)
                    {
                        VerifyTypeReference(param.ParameterType, $"{methodContext} (Param {param.Name})", errors, checkedSet);
                    }

                    foreach (var gp in method.GenericParameters)
                    {
                        foreach (var constraint in gp.Constraints)
                        {
                            VerifyTypeReference(constraint.ConstraintType, $"{methodContext} (GenericConstraint)", errors, checkedSet);
                        }
                    }

                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (var variable in method.Body.Variables)
                    {
                        VerifyTypeReference(variable.VariableType, $"{methodContext} (Local {variable.Index})", errors, checkedSet);
                    }

                    foreach (var eh in method.Body.ExceptionHandlers)
                    {
                        if (eh.CatchType != null)
                        {
                            VerifyTypeReference(eh.CatchType, $"{methodContext} (CatchType)", errors, checkedSet);
                        }
                    }

                    foreach (var instr in method.Body.Instructions)
                    {
                        switch (instr.Operand)
                        {
                            case TypeReference tr:
                                VerifyTypeReference(tr, $"{methodContext} IL_{instr.Offset:X4}", errors, checkedSet);
                                break;

                            case MethodReference mr:
                                VerifyMethodReference(mr, $"{methodContext} IL_{instr.Offset:X4}", errors, checkedSet);
                                break;

                            case FieldReference fr:
                                VerifyFieldReference(fr, $"{methodContext} IL_{instr.Offset:X4}", errors, checkedSet);
                                break;
                        }
                    }
                }
            }

            Assert.True(checkedSet.Count > 0, "Expected game assembly CIL references in ValheimDeathrun.dll.");
            Assert.True(errors.Count == 0, "CIL game assembly reference audit failed:\n" + string.Join("\n", errors));
        }

        // 3. Zero ZNet.IsDedicated() calls anywhere in ValheimDeathrun.dll
        [Fact]
        public void AllMethods_NeverCallDeprecatedZNetIsDedicated()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr &&
                            string.Equals(mr.DeclaringType?.Name, "ZNet", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "IsDedicated", StringComparison.Ordinal))
                        {
                            violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Valheim 1.0.12 guardrail violated: ZNet.IsDedicated() must never be called (use ZNet.instance.IsServer() or GUIManager.IsHeadless()). Violations:\n" +
                string.Join("\n", violations));
        }

        // 3b. Zero UnityEngine.GameObject.CreatePrimitive calls anywhere in ValheimDeathrun.dll
        [Fact]
        public void AllMethods_NeverCallGameObjectCreatePrimitive()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr &&
                            string.Equals(mr.DeclaringType?.FullName, "UnityEngine.GameObject", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "CreatePrimitive", StringComparison.Ordinal))
                        {
                            violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Visual fidelity guardrail violated: UnityEngine.GameObject.CreatePrimitive must never be called in ValheimDeathrun.dll (use authentic Valheim prefabs instead). Violations:\n" +
                string.Join("\n", violations));
        }

        // 4. Zero System.Collections.Generic.Queue references in ValheimDeathrun.dll
        [Fact]
        public void AllTypesAndCil_NeverReferenceGenericQueue()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();

            static bool IsGenericQueueRef(TypeReference? tr)
            {
                if (tr == null) return false;
                if (tr is GenericInstanceType git)
                {
                    if (IsGenericQueueRef(git.ElementType)) return true;
                    if (git.GenericArguments.Any(IsGenericQueueRef)) return true;
                }
                var elem = UnwrapTypeSpec(tr);
                return elem.FullName.StartsWith("System.Collections.Generic.Queue", StringComparison.Ordinal);
            }

            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (FieldDefinition field in type.Fields)
                {
                    if (IsGenericQueueRef(field.FieldType))
                    {
                        violations.Add($"{type.FullName}.{field.Name} (Field): {field.FieldType.FullName}");
                    }
                }

                foreach (PropertyDefinition prop in type.Properties)
                {
                    if (IsGenericQueueRef(prop.PropertyType))
                    {
                        violations.Add($"{type.FullName}.{prop.Name} (Property): {prop.PropertyType.FullName}");
                    }
                }

                foreach (MethodDefinition method in type.Methods)
                {
                    string ctx = $"{type.FullName}.{method.Name}";
                    if (IsGenericQueueRef(method.ReturnType))
                    {
                        violations.Add($"{ctx} (ReturnType): {method.ReturnType.FullName}");
                    }
                    foreach (var p in method.Parameters)
                    {
                        if (IsGenericQueueRef(p.ParameterType))
                        {
                            violations.Add($"{ctx} (Param {p.Name}): {p.ParameterType.FullName}");
                        }
                    }

                    if (!method.HasBody) continue;

                    foreach (var v in method.Body.Variables)
                    {
                        if (IsGenericQueueRef(v.VariableType))
                        {
                            violations.Add($"{ctx} (Local {v.Index}): {v.VariableType.FullName}");
                        }
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.Operand is TypeReference tr && IsGenericQueueRef(tr))
                        {
                            violations.Add($"{ctx} IL_{instr.Offset:X4} (TypeRef): {tr.FullName}");
                        }
                        else if (instr.Operand is MethodReference mr &&
                                 (IsGenericQueueRef(mr.DeclaringType) || IsGenericQueueRef(mr.ReturnType) || mr.Parameters.Any(p => IsGenericQueueRef(p.ParameterType))))
                        {
                            violations.Add($"{ctx} IL_{instr.Offset:X4} (MethodRef): {mr.FullName}");
                        }
                        else if (instr.Operand is FieldReference fr &&
                                 (IsGenericQueueRef(fr.DeclaringType) || IsGenericQueueRef(fr.FieldType)))
                        {
                            violations.Add($"{ctx} IL_{instr.Offset:X4} (FieldRef): {fr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "NetStandard guardrail violated: System.Collections.Generic.Queue<T> must never be referenced in ValheimDeathrun.dll. Violations:\n" +
                string.Join("\n", violations));
        }

        // 5. Every ZDO.Set(string, ...) literal key string in ValheimDeathrun.dll is inside DeathrunZdoKeys.AllAllowedKeys (dr_*)
        [Fact]
        public void AllZdoSetStringLiteralKeys_AreInDeathrunZdoKeysAllowlist()
        {
            Assert.NotNull(DeathrunZdoKeys.AllAllowedKeys);
            var allowedKeys = new HashSet<string>(DeathrunZdoKeys.AllAllowedKeys, StringComparer.Ordinal);
            Assert.NotEmpty(allowedKeys);
            foreach (string key in allowedKeys)
            {
                Assert.True(
                    key.StartsWith("dr_", StringComparison.Ordinal),
                    $"Every allowed ZDO key in DeathrunZdoKeys.AllAllowedKeys must start with 'dr_', found '{key}'.");
            }

            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;

                    var instrs = method.Body.Instructions;
                    for (int i = 0; i < instrs.Count; i++)
                    {
                        Instruction instr = instrs[i];
                        if ((instr.OpCode != OpCodes.Call && instr.OpCode != OpCodes.Callvirt) ||
                            instr.Operand is not MethodReference mr)
                        {
                            continue;
                        }

                        if (!string.Equals(mr.DeclaringType?.Name, "ZDO", StringComparison.Ordinal) ||
                            !string.Equals(mr.Name, "Set", StringComparison.Ordinal) ||
                            mr.Parameters.Count < 2 ||
                            mr.Parameters[0].ParameterType.FullName != "System.String")
                        {
                            continue;
                        }

                        // Find the string literal loaded for parameter 0 (key) by walking backward over argument stack pushes
                        string? literalKey = TryFindStringArg0Literal(instrs, i, mr.Parameters.Count);
                        if (literalKey != null && !allowedKeys.Contains(literalKey))
                        {
                            violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4}: ZDO.Set(\"{literalKey}\", ...) is not in DeathrunZdoKeys.AllAllowedKeys.");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "ZDO key allowlist violation (all ZDO.Set string keys must belong to DeathrunZdoKeys.AllAllowedKeys with 'dr_' prefix):\n" +
                string.Join("\n", violations));
        }

        // 6. Every type in ValheimDeathrun.dll implementing Hoverable declares all 3 methods (GetHoverText, GetHoverName, GetHoverOffset returning System.Single)
        [Fact]
        public void AllHoverableImplementations_DeclareAllThreeValheim10Methods()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var errors = new List<string>();
            int hoverableTypesCount = 0;

            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                if (!ImplementsInterface(type, "Hoverable"))
                {
                    continue;
                }

                hoverableTypesCount++;

                MethodDefinition? getHoverText = FindMethodInTypeHierarchy(type, "GetHoverText", 0);
                if (getHoverText == null || getHoverText.ReturnType.FullName != "System.String")
                {
                    errors.Add($"{type.FullName}: Missing or invalid Hoverable.GetHoverText() -> System.String.");
                }

                MethodDefinition? getHoverName = FindMethodInTypeHierarchy(type, "GetHoverName", 0);
                if (getHoverName == null || getHoverName.ReturnType.FullName != "System.String")
                {
                    errors.Add($"{type.FullName}: Missing or invalid Hoverable.GetHoverName() -> System.String.");
                }

                MethodDefinition? getHoverOffset = FindMethodInTypeHierarchy(type, "GetHoverOffset", 0);
                if (getHoverOffset == null || getHoverOffset.ReturnType.FullName != "System.Single")
                {
                    errors.Add($"{type.FullName}: Missing or invalid Valheim 1.0 Hoverable.GetHoverOffset() -> System.Single (found: {getHoverOffset?.ReturnType.FullName ?? "missing"}).");
                }
            }

            Assert.True(hoverableTypesCount > 0, "Expected at least one Hoverable implementation in ValheimDeathrun.dll (e.g. LokiTrapLever).");
            Assert.True(errors.Count == 0, "Valheim 1.0 3-method Hoverable audit failed:\n" + string.Join("\n", errors));
        }

        // 7. Every Character.Message call uses the 5-argument overload
        [Fact]
        public void AllCharacterMessageCalls_UseValheim10FiveArgOverload()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if ((instr.OpCode != OpCodes.Call && instr.OpCode != OpCodes.Callvirt) ||
                            instr.Operand is not MethodReference mr)
                        {
                            continue;
                        }

                        if (!string.Equals(mr.Name, "Message", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string? declName = mr.DeclaringType?.Name;
                        if (string.Equals(declName, "Character", StringComparison.Ordinal) ||
                            string.Equals(declName, "Player", StringComparison.Ordinal) ||
                            string.Equals(declName, "Humanoid", StringComparison.Ordinal))
                        {
                            if (mr.Parameters.Count != 5)
                            {
                                violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName} (expected 5 args, found {mr.Parameters.Count})");
                            }
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Valheim 1.0 Character.Message guardrail violated (must use 5-arg overload):\n" + string.Join("\n", violations));
        }

        // 8. Every ZInput.GetJoyRightStickX / GetJoyRightStickY call is parameterless
        [Fact]
        public void AllZInputRightStickCalls_AreParameterless()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if ((instr.OpCode != OpCodes.Call && instr.OpCode != OpCodes.Callvirt) ||
                            instr.Operand is not MethodReference mr)
                        {
                            continue;
                        }

                        if (string.Equals(mr.DeclaringType?.Name, "ZInput", StringComparison.Ordinal) &&
                            (string.Equals(mr.Name, "GetJoyRightStickX", StringComparison.Ordinal) ||
                             string.Equals(mr.Name, "GetJoyRightStickY", StringComparison.Ordinal)))
                        {
                            if (mr.Parameters.Count != 0)
                            {
                                violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName} (must be parameterless in Valheim 1.0.14+)");
                            }
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Valheim 1.0.14+ ZInput right-stick guardrail violated:\n" + string.Join("\n", violations));
        }

        // 9. Zero Assembly.Load* / System.Reflection loading of assembly_valheim in test code
        [Fact]
        public void TestSuite_NeverLoadsGameAssembliesViaSystemReflection()
        {
            string testAsmPath = typeof(HookCheckTests).Assembly.Location;
            Assert.True(File.Exists(testAsmPath), $"Test assembly not found at {testAsmPath}");

            using var testAssembly = AssemblyDefinition.ReadAssembly(testAsmPath, new ReaderParameters { ReadSymbols = false });
            var violations = new List<string>();

            foreach (TypeDefinition type in CollectAllTypes(testAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if ((instr.OpCode != OpCodes.Call && instr.OpCode != OpCodes.Callvirt) ||
                            instr.Operand is not MethodReference mr)
                        {
                            continue;
                        }

                        string declFull = mr.DeclaringType?.FullName ?? string.Empty;
                        if ((declFull == "System.Reflection.Assembly" && mr.Name.StartsWith("Load", StringComparison.Ordinal)) ||
                            (declFull == "System.Reflection.Assembly" && mr.Name == "UnsafeLoadFrom") ||
                            (declFull == "System.Runtime.Loader.AssemblyLoadContext" && mr.Name.StartsWith("LoadFrom", StringComparison.Ordinal)))
                        {
                            violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {mr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Test suite MUST NEVER load assembly_valheim or game assemblies via System.Reflection (use Mono.Cecil only). Violations:\n" +
                string.Join("\n", violations));
        }

        // 10. Version parity across ValheimDeathrun.csproj, Plugin.cs, packaging/manifest.json, packaging/thunderstore.toml (1.1.2)
        [Fact]
        public void VersionMetadata_FourWayParity_AndPackagingInvariants()
        {
            string repoRoot = FindRepoRoot();
            string csprojPath = Path.Combine(repoRoot, "src", "ValheimDeathrun", "ValheimDeathrun.csproj");
            string pluginPath = Path.Combine(repoRoot, "src", "ValheimDeathrun", "Plugin.cs");
            string manifestPath = Path.Combine(repoRoot, "packaging", "manifest.json");
            string tomlPath = Path.Combine(repoRoot, "packaging", "thunderstore.toml");
            string iconPath = Path.Combine(repoRoot, "packaging", "icon.png");

            Assert.True(File.Exists(csprojPath), $"Missing {csprojPath}");
            Assert.True(File.Exists(pluginPath), $"Missing {pluginPath}");
            Assert.True(File.Exists(manifestPath), $"Missing {manifestPath}");
            Assert.True(File.Exists(tomlPath), $"Missing {tomlPath}");
            Assert.True(File.Exists(iconPath), $"Missing {iconPath}");

            // Check csproj <Version>
            string csprojText = File.ReadAllText(csprojPath, Encoding.UTF8);
            Match csprojMatch = Regex.Match(csprojText, @"<Version>([^<]+)</Version>");
            Assert.True(csprojMatch.Success, "Missing <Version> in ValheimDeathrun.csproj");
            string csprojVer = csprojMatch.Groups[1].Value.Trim();

            // Check Plugin.cs + compiled [BepInPlugin] attribute
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });
            TypeDefinition? pluginType = modAssembly.MainModule.GetType("ValheimDeathrun.Plugin");
            Assert.NotNull(pluginType);

            CustomAttribute? bepInPluginAttr = pluginType!.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == "BepInEx.BepInPlugin");
            Assert.NotNull(bepInPluginAttr);
            Assert.Equal("com.nharder.valheimdeathrun", bepInPluginAttr!.ConstructorArguments[0].Value as string);
            Assert.Equal("ValheimDeathrun", bepInPluginAttr.ConstructorArguments[1].Value as string);
            string pluginVer = bepInPluginAttr.ConstructorArguments[2].Value as string ?? string.Empty;

            // Check manifest.json (strictly UTF-8 WITHOUT BOM)
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            Assert.False(
                manifestBytes.Length >= 3 && manifestBytes[0] == 0xEF && manifestBytes[1] == 0xBB && manifestBytes[2] == 0xBF,
                "packaging/manifest.json MUST be UTF-8 WITHOUT BOM.");

            using JsonDocument manifestDoc = JsonDocument.Parse(manifestBytes);
            JsonElement root = manifestDoc.RootElement;
            Assert.Equal("ValheimDeathrun", root.GetProperty("name").GetString());
            string manifestVer = root.GetProperty("version_number").GetString() ?? string.Empty;
            string description = root.GetProperty("description").GetString() ?? string.Empty;
            Assert.True(description.Length > 0 && description.Length <= 250, $"manifest.json description must be 1..250 chars, got {description.Length}.");

            List<string> deps = root.GetProperty("dependencies").EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
            Assert.Contains("denikson-BepInExPack_Valheim-5.4.2360", deps);
            Assert.Contains("ValheimModding-Jotunn-2.30.3", deps);

            // Check thunderstore.toml
            string tomlText = File.ReadAllText(tomlPath, Encoding.UTF8);
            Match tomlMatch = Regex.Match(tomlText, @"versionNumber\s*=\s*""([^""]+)""");
            Assert.True(tomlMatch.Success, "Missing versionNumber in packaging/thunderstore.toml");
            string tomlVer = tomlMatch.Groups[1].Value.Trim();

            Assert.Equal("1.2.0", csprojVer);
            Assert.Equal("1.2.0", pluginVer);
            Assert.Equal("1.2.0", manifestVer);
            Assert.Equal("1.2.0", tomlVer);

            // Verify 256x256 PNG IHDR on packaging/icon.png
            byte[] png = File.ReadAllBytes(iconPath);
            Assert.True(png.Length >= 24, "packaging/icon.png is too small to be a valid PNG.");
            byte[] pngSig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            Assert.Equal(pngSig, png.Take(8).ToArray());
            Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
            uint width = ((uint)png[16] << 24) | ((uint)png[17] << 16) | ((uint)png[18] << 8) | png[19];
            uint height = ((uint)png[20] << 24) | ((uint)png[21] << 16) | ((uint)png[22] << 8) | png[23];
            Assert.Equal(256u, width);
            Assert.Equal(256u, height);
        }

        // 11. Verify all v1.1.0 Harmony patch targets resolve cleanly in assembly_valheim.dll via Mono.Cecil 0.11.6
        [Fact]
        public void V110HarmonyPatchTargets_ResolveCleanlyInAssemblyValheim()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            var readerParams = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };

            string valheimDllPath = Path.Combine(managedDir, "assembly_valheim.dll");
            Assert.True(File.Exists(valheimDllPath), $"Missing {valheimDllPath}");

            using var valheimAsm = AssemblyDefinition.ReadAssembly(valheimDllPath, readerParams);
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, readerParams);

            var requiredTargets = new (string TypeName, string MethodName)[]
            {
                ("Player", "RemovePiece"),
                ("WearNTear", "RPC_Remove"),
                ("Minimap", "UpdateExplore"),
                ("Minimap", "CenterMap"),
                ("AudioMan", "SetIndoor"),
                ("GameCamera", "UpdateCamera"),
                ("Pathfinding", "GetTilePos"),
                ("Pathfinding", "IsUnderTerrain"),
                ("ZNetScene", "RemoveObjects")
            };

            var errors = new List<string>();
            var patchedPairs = new HashSet<string>(StringComparer.Ordinal);

            // Collect all HarmonyPatch (DeclaringType.Name, MethodName) pairs declared in ValheimDeathrun.dll
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                HarmonyPatchSpec? classSpec = MergeSpecs(GetHarmonyPatchSpecs(type.CustomAttributes));
                if (classSpec != null && !string.IsNullOrEmpty(classSpec.MethodName))
                {
                    string declName = classSpec.DeclaringType?.Name ?? classSpec.DeclaringTypeName ?? string.Empty;
                    if (!string.IsNullOrEmpty(declName))
                    {
                        patchedPairs.Add($"{declName}.{classSpec.MethodName}");
                    }
                }

                foreach (MethodDefinition method in type.Methods)
                {
                    HarmonyPatchSpec? methodSpec = MergeSpecs(GetHarmonyPatchSpecs(method.CustomAttributes));
                    if (methodSpec == null)
                    {
                        continue;
                    }

                    HarmonyPatchSpec effective = classSpec?.Clone() ?? new HarmonyPatchSpec();
                    effective.MergeFrom(methodSpec);
                    string declName = effective.DeclaringType?.Name ?? effective.DeclaringTypeName ?? string.Empty;
                    if (!string.IsNullOrEmpty(declName) && !string.IsNullOrEmpty(effective.MethodName))
                    {
                        patchedPairs.Add($"{declName}.{effective.MethodName}");
                    }
                }
            }

            foreach (var (typeName, methodName) in requiredTargets)
            {
                TypeDefinition? targetType = valheimAsm.MainModule.GetType(typeName);
                if (targetType == null)
                {
                    errors.Add($"Valheim 1.0 assembly_valheim.dll is missing type '{typeName}'.");
                    continue;
                }

                List<MethodDefinition> methods = FindMethodsInHierarchy(targetType, methodName);
                if (methods.Count == 0)
                {
                    errors.Add($"Valheim 1.0 assembly_valheim.dll is missing method '{typeName}.{methodName}'.");
                }

                string key = $"{typeName}.{methodName}";
                if (!patchedPairs.Contains(key))
                {
                    errors.Add($"ValheimDeathrun.dll does not declare a [HarmonyPatch] for v1.1.0 target '{key}'.");
                }
            }

            Assert.True(errors.Count == 0, "v1.1.0 Harmony patch target audit failed:\n" + string.Join("\n", errors));
        }

        // 12. Phase-3 Animation Audit: VikingVisualCloneFactory uses verified Valheim 1.0 hashes & zero "onground" typos
        [Fact]
        public void VikingVisualCloneFactory_UsesVerifiedValheim10AnimatorHashes_AndZeroOngroundTypo()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var ongroundViolations = new List<string>();
            var factoryLiterals = new HashSet<string>(StringComparer.Ordinal);
            bool foundFactory = false;

            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                bool isFactory = string.Equals(type.FullName, "ValheimDeathrun.Visuals.VikingVisualCloneFactory", StringComparison.Ordinal) ||
                                 type.FullName.StartsWith("ValheimDeathrun.Visuals.VikingVisualCloneFactory/", StringComparison.Ordinal);
                if (isFactory)
                {
                    foundFactory = true;
                }

                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.OpCode == OpCodes.Ldstr && instr.Operand is string s)
                        {
                            if (string.Equals(s, "onground", StringComparison.Ordinal))
                            {
                                ongroundViolations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> \"onground\"");
                            }

                            if (isFactory)
                            {
                                factoryLiterals.Add(s);
                            }
                        }
                    }
                }
            }

            Assert.True(foundFactory, "Expected ValheimDeathrun.Visuals.VikingVisualCloneFactory in ValheimDeathrun.dll.");
            Assert.True(
                ongroundViolations.Count == 0,
                "Case-sensitive Animator parameter bug detected: lowercase \"onground\" must be \"onGround\". Violations:\n" +
                string.Join("\n", ongroundViolations));

            foreach (string required in new[] { "onGround", "swing_longsword0", "knife_stab0", "throw_bomb", "statei", "statef" })
            {
                Assert.True(
                    factoryLiterals.Contains(required),
                    $"VikingVisualCloneFactory must hash verified Valheim 1.0 Animator parameter \"{required}\".");
            }
        }

        // 13. Phase-3 Stripped Mythic Visual Audit: SpawnStrippedMythicVisual sets animator.fireEvents = false BEFORE SetActive(true)
        [Fact]
        public void SpawnStrippedMythicVisual_DisablesAnimatorFireEventsBeforeActivation()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            TypeDefinition? mythicType = modAssembly.MainModule.GetType("ValheimDeathrun.Combat.DeathrunMythicTwistsController");
            Assert.NotNull(mythicType);

            MethodDefinition? spawnMethod = mythicType!.Methods.FirstOrDefault(m => m.Name == "SpawnStrippedMythicVisual");
            Assert.NotNull(spawnMethod);
            Assert.True(spawnMethod!.HasBody);

            static bool MethodDisablesAnimatorFireEvents(MethodDefinition m)
            {
                if (!m.HasBody) return false;
                var list = m.Body.Instructions;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Operand is MethodReference mr &&
                        string.Equals(mr.DeclaringType?.Name, "Animator", StringComparison.Ordinal) &&
                        string.Equals(mr.Name, "set_fireEvents", StringComparison.Ordinal))
                    {
                        if (i > 0 && list[i - 1].OpCode == OpCodes.Ldc_I4_0)
                        {
                            return true;
                        }
                    }
                }
                return false;
            }

            var instrs = spawnMethod.Body.Instructions;
            int fireEventsDisableIdx = -1;
            int setActiveIdx = -1;

            for (int i = 0; i < instrs.Count; i++)
            {
                if (instrs[i].Operand is not MethodReference mr)
                {
                    continue;
                }

                if (string.Equals(mr.DeclaringType?.Name, "Animator", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "set_fireEvents", StringComparison.Ordinal) &&
                    i > 0 && instrs[i - 1].OpCode == OpCodes.Ldc_I4_0)
                {
                    if (fireEventsDisableIdx < 0) fireEventsDisableIdx = i;
                }
                else if (string.Equals(mr.DeclaringType?.FullName, mythicType.FullName, StringComparison.Ordinal))
                {
                    MethodDefinition? helper = mythicType.Methods.FirstOrDefault(m => m.Name == mr.Name);
                    if (helper != null && MethodDisablesAnimatorFireEvents(helper) && fireEventsDisableIdx < 0)
                    {
                        fireEventsDisableIdx = i;
                    }
                }
                else if (string.Equals(mr.DeclaringType?.Name, "GameObject", StringComparison.Ordinal) &&
                         string.Equals(mr.Name, "SetActive", StringComparison.Ordinal))
                {
                    if (setActiveIdx < 0) setActiveIdx = i;
                }
            }

            Assert.True(
                fireEventsDisableIdx >= 0,
                "DeathrunMythicTwistsController.SpawnStrippedMythicVisual must set animator.fireEvents = false (directly or via helper).");
            Assert.True(
                setActiveIdx >= 0 && fireEventsDisableIdx < setActiveIdx,
                $"animator.fireEvents = false (IL index {fireEventsDisableIdx}) MUST execute strictly before GameObject.SetActive(true) (IL index {setActiveIdx}).");
        }

        // 14. Phase-3 Icon Atlas Audit: DeathrunIconAtlas headless gate, HideAndDontSave, Clamp/Bilinear, DrawTextureWithTexCoords & zero m_icons mutation
        [Fact]
        public void DeathrunIconAtlas_EnforcesHeadlessGuard_HideAndDontSave_AndZeroVanillaIconMutations()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            TypeDefinition? atlasType = modAssembly.MainModule.GetType("ValheimDeathrun.UI.DeathrunIconAtlas");
            Assert.NotNull(atlasType);

            // Verify all 28 icon key constants exist and are unique
            var keyConstants = atlasType!.Fields
                .Where(f => f.IsLiteral && f.FieldType.FullName == "System.String" && f.Name.StartsWith("Key", StringComparison.Ordinal))
                .Select(f => f.Constant as string ?? string.Empty)
                .ToList();
            Assert.Equal(28, keyConstants.Count);
            Assert.Equal(28, keyConstants.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(keyConstants, k => Assert.False(string.IsNullOrWhiteSpace(k)));

            bool callsIsHeadless = false;
            bool setsHideAndDontSave = false;
            bool setsBilinear = false;
            bool setsClamp = false;
            bool callsDrawTextureWithTexCoords = false;

            foreach (MethodDefinition method in atlasType.Methods)
            {
                if (!method.HasBody) continue;
                var instrs = method.Body.Instructions;
                for (int i = 0; i < instrs.Count; i++)
                {
                    if (instrs[i].Operand is not MethodReference mr) continue;

                    if (string.Equals(mr.DeclaringType?.Name, "GUIManager", StringComparison.Ordinal) &&
                        string.Equals(mr.Name, "IsHeadless", StringComparison.Ordinal))
                    {
                        callsIsHeadless = true;
                    }
                    else if (string.Equals(mr.Name, "set_hideFlags", StringComparison.Ordinal))
                    {
                        setsHideAndDontSave = true;
                    }
                    else if (string.Equals(mr.Name, "set_filterMode", StringComparison.Ordinal))
                    {
                        setsBilinear = true;
                    }
                    else if (string.Equals(mr.Name, "set_wrapMode", StringComparison.Ordinal))
                    {
                        setsClamp = true;
                    }
                    else if (string.Equals(mr.DeclaringType?.Name, "GUI", StringComparison.Ordinal) &&
                             string.Equals(mr.Name, "DrawTextureWithTexCoords", StringComparison.Ordinal))
                    {
                        callsDrawTextureWithTexCoords = true;
                    }
                }
            }

            Assert.True(callsIsHeadless, "DeathrunIconAtlas must guard Texture2D creation behind GUIManager.IsHeadless().");
            Assert.True(setsHideAndDontSave, "DeathrunIconAtlas must stamp HideFlags.HideAndDontSave on its atlas Texture2D.");
            Assert.True(setsBilinear, "DeathrunIconAtlas must configure FilterMode.Bilinear.");
            Assert.True(setsClamp, "DeathrunIconAtlas must configure TextureWrapMode.Clamp.");
            Assert.True(callsDrawTextureWithTexCoords, "DeathrunIconAtlas must render via zero-GC GUI.DrawTextureWithTexCoords.");

            // Zero writes to ItemDrop.ItemData.SharedData::m_icons anywhere in ValheimDeathrun.dll
            var iconMutations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if ((instr.OpCode == OpCodes.Stfld || instr.OpCode == OpCodes.Stsfld) &&
                            instr.Operand is FieldReference fr &&
                            string.Equals(fr.Name, "m_icons", StringComparison.Ordinal))
                        {
                            iconMutations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> {fr.FullName}");
                        }
                    }
                }
            }

            Assert.True(
                iconMutations.Count == 0,
                "ValheimDeathrun must NEVER mutate vanilla ItemDrop.ItemData.SharedData::m_icons:\n" + string.Join("\n", iconMutations));
        }

        // 15. Phase-3 Emote Safety Audit: Zero "clap" or "emote_clap" strings anywhere in ValheimDeathrun.dll
        [Fact]
        public void AllMethods_NeverEmitInvalidClapEmoteLiteral()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var violations = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (Instruction instr in method.Body.Instructions)
                    {
                        if (instr.OpCode == OpCodes.Ldstr && instr.Operand is string s)
                        {
                            if (string.Equals(s, "clap", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(s, "emote_clap", StringComparison.OrdinalIgnoreCase))
                            {
                                violations.Add($"{type.FullName}.{method.Name} IL_{instr.Offset:X4} -> \"{s}\"");
                            }
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "Valheim 1.0 has NO \"clap\" emote. Found invalid literal(s):\n" + string.Join("\n", violations));
        }

        // 16. Phase-3 Prefab Alias Audit: DeathrunCourseManager.ResolveCoursePrefabName maps Piece_grausten_* and woodwall
        [Fact]
        public void DeathrunCourseManager_ResolveCoursePrefabName_MapsValheim10CaseSensitiveAliases()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            TypeDefinition? mgrType = modAssembly.MainModule.GetType("ValheimDeathrun.Arena.DeathrunCourseManager");
            Assert.NotNull(mgrType);

            MethodDefinition? aliasMethod = mgrType!.Methods.FirstOrDefault(m => m.Name == "ResolveCoursePrefabName");
            Assert.NotNull(aliasMethod);
            Assert.True(aliasMethod!.HasBody);

            var literals = aliasMethod.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);

            foreach (string required in new[]
            {
                "grausten_floor_2x2",
                "Piece_grausten_floor_2x2",
                "grausten_wall_2x2",
                "Piece_grausten_wall_2x2",
                "grausten_pillar_medium",
                "Piece_grausten_pillarbase_medium",
                "wood_wall",
                "woodwall"
            })
            {
                Assert.True(
                    literals.Contains(required),
                    $"DeathrunCourseManager.ResolveCoursePrefabName must handle Valheim 1.0 prefab token \"{required}\".");
            }
        }

        // 17. Phase-3 RPC Registry Audit: All 24 DR_* channels registered including DR_SpleefTileWarn & DR_HotPotatoSync
        [Fact]
        public void DeathrunRpcBus_RegistersAll24DrChannels_IncludingSpleefAndHotPotato()
        {
            Assert.Equal(24, DeathrunRpcNames.AllRpcNames.Length);
            Assert.Equal(24, DeathrunRpcNames.AllRpcNames.Distinct(StringComparer.Ordinal).Count());
            Assert.All(DeathrunRpcNames.AllRpcNames, name => Assert.StartsWith("DR_", name, StringComparison.Ordinal));
            Assert.Contains("DR_SpleefTileWarn", DeathrunRpcNames.AllRpcNames);
            Assert.Contains("DR_HotPotatoSync", DeathrunRpcNames.AllRpcNames);

            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            TypeDefinition? rpcBus = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunRpcBus");
            Assert.NotNull(rpcBus);
            MethodDefinition? reg = rpcBus!.Methods.FirstOrDefault(m => m.Name == "RegisterRpcs");
            Assert.NotNull(reg);
            Assert.True(reg!.HasBody);

            var regStrings = reg.Body.Instructions
                .Where(i => i.OpCode == OpCodes.Ldstr && i.Operand is string)
                .Select(i => (string)i.Operand)
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains("DR_SpleefTileWarn", regStrings);
            Assert.Contains("DR_HotPotatoSync", regStrings);
        }

        // 18. Phase-3 Coexistence Guard: ZERO new ConfigEntry<KeyCode> hotkeys (exact 4-hotkey contract preserved)
        [Fact]
        public void DeathrunConfig_PreservesExactFourHotkeyContract_ZeroNewKeyCodes()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            var keyCodeEntries = new List<string>();
            foreach (TypeDefinition type in CollectAllTypes(modAssembly.MainModule))
            {
                foreach (PropertyDefinition prop in type.Properties)
                {
                    if (prop.PropertyType is GenericInstanceType git &&
                        git.ElementType.Name.StartsWith("ConfigEntry", StringComparison.Ordinal) &&
                        git.GenericArguments.Any(a => string.Equals(a.Name, "KeyCode", StringComparison.Ordinal)))
                    {
                        keyCodeEntries.Add($"{type.Name}.{prop.Name}");
                    }
                }
            }

            Assert.Equal(4, keyCodeEntries.Count);
            Assert.Contains("DeathrunConfig.MenuKey", keyCodeEntries);
            Assert.Contains("DeathrunConfig.ScoreboardKey", keyCodeEntries);
            Assert.Contains("DeathrunConfig.ActionKey", keyCodeEntries);
            Assert.Contains("DeathrunConfig.SecondaryKey", keyCodeEntries);
        }

        // 19. Phase-3 Anti-Spoofing Guard: All client-facing RPC handlers in DeathrunRpcBus call IsFromAuthoritativeServer
        [Fact]
        public void AllClientRpcHandlers_CheckIsFromAuthoritativeServer()
        {
            var (modPath, managedDir) = LocateArtifacts();
            using var resolver = new ValheimAssemblyResolver(BuildResolverSearchDirs(modPath, managedDir));
            using var modAssembly = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

            TypeDefinition? rpcBus = modAssembly.MainModule.GetType("ValheimDeathrun.Match.DeathrunRpcBus");
            Assert.NotNull(rpcBus);

            string[] clientHandlers =
            {
                "HandleMatchState",
                "HandleTrapStateSync",
                "HandleDerbyBombBoom",
                "HandleDerbyPowerupPickup",
                "HandleScoreboardSync",
                "HandleBalanceSync",
                "HandlePersonalBestSync",
                "HandleTeleportPeer",
                "HandleTrapImpulse",
                "HandleBotSync",
                "HandleCustomCourseSync",
                "HandleKillcamEvent",
                "HandleForceDismount",
                "HandleMatchAwardsSync",
                "HandleSpleefTileWarn",
                "HandleHotPotatoSync"
            };

            foreach (string handlerName in clientHandlers)
            {
                MethodDefinition? handler = rpcBus!.Methods.FirstOrDefault(m => m.Name == handlerName);
                Assert.NotNull(handler);
                Assert.True(handler!.HasBody);

                bool checksServer = handler.Body.Instructions.Any(
                    i => i.Operand is MethodReference mr &&
                         string.Equals(mr.Name, "IsFromAuthoritativeServer", StringComparison.Ordinal));
                Assert.True(checksServer, $"DeathrunRpcBus.{handlerName} must guard entry with IsFromAuthoritativeServer(sender).");
            }
        }

        internal static (string ModPath, string ManagedDir) LocateArtifacts()
        {
            string repoRoot = FindRepoRoot();

            string? managedDir = Environment.GetEnvironmentVariable("MANAGED_DIR");
            if (string.IsNullOrWhiteSpace(managedDir) || !File.Exists(Path.Combine(managedDir, "assembly_valheim.dll")))
            {
                string parentManaged = Path.GetFullPath(Path.Combine(repoRoot, "..", ".valheim-server", "valheim_server_Data", "Managed"));
                string localManaged = Path.GetFullPath(Path.Combine(repoRoot, ".valheim-server", "valheim_server_Data", "Managed"));

                if (File.Exists(Path.Combine(parentManaged, "assembly_valheim.dll")))
                {
                    managedDir = parentManaged;
                }
                else if (File.Exists(Path.Combine(localManaged, "assembly_valheim.dll")))
                {
                    managedDir = localManaged;
                }
            }

            Assert.True(
                !string.IsNullOrWhiteSpace(managedDir) && File.Exists(Path.Combine(managedDir, "assembly_valheim.dll")),
                $"Valheim 1.0 ManagedDir not found. Set MANAGED_DIR or populate ../.valheim-server/valheim_server_Data/Managed or ./.valheim-server/valheim_server_Data/Managed. RepoRoot={repoRoot}");

            string releaseDll = Path.Combine(repoRoot, "src", "ValheimDeathrun", "bin", "Release", "net48", "ValheimDeathrun.dll");
            string debugDll = Path.Combine(repoRoot, "src", "ValheimDeathrun", "bin", "Debug", "net48", "ValheimDeathrun.dll");

            bool runningDebug = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
            string? modPath = null;

            if (runningDebug)
            {
                if (File.Exists(debugDll)) modPath = debugDll;
                else if (File.Exists(releaseDll)) modPath = releaseDll;
            }
            else
            {
                if (File.Exists(releaseDll)) modPath = releaseDll;
                else if (File.Exists(debugDll)) modPath = debugDll;
            }

            Assert.True(
                modPath != null && File.Exists(modPath),
                $"Built ValheimDeathrun.dll not found at '{releaseDll}' or '{debugDll}'. Run dotnet build first.");

            return (modPath!, managedDir!);
        }

        internal static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ValheimDeathrun.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }

            dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ValheimDeathrun.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate ValheimDeathrun.sln walking up from test directory.");
        }

        private static string[] BuildResolverSearchDirs(string modPath, string managedDir)
        {
            var dirs = new List<string>
            {
                managedDir,
                Path.GetDirectoryName(modPath)!,
                AppContext.BaseDirectory
            };

            var packageRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string repoRoot = FindRepoRoot();
            string assetsJsonPath = Path.Combine(repoRoot, "src", "ValheimDeathrun", "obj", "project.assets.json");
            if (File.Exists(assetsJsonPath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(assetsJsonPath));
                    if (doc.RootElement.TryGetProperty("packageFolders", out JsonElement folders))
                    {
                        foreach (JsonProperty prop in folders.EnumerateObject())
                        {
                            if (!string.IsNullOrWhiteSpace(prop.Name) && Directory.Exists(prop.Name))
                            {
                                packageRoots.Add(prop.Name);
                            }
                        }
                    }

                    var libraryPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (doc.RootElement.TryGetProperty("libraries", out JsonElement libraries))
                    {
                        foreach (JsonProperty libProp in libraries.EnumerateObject())
                        {
                            if (libProp.Value.TryGetProperty("path", out JsonElement pathEl) &&
                                pathEl.ValueKind == JsonValueKind.String)
                            {
                                string? relPath = pathEl.GetString();
                                if (!string.IsNullOrWhiteSpace(relPath))
                                {
                                    libraryPaths[libProp.Name] = relPath!;
                                }
                            }
                        }
                    }

                    if (doc.RootElement.TryGetProperty("targets", out JsonElement targets))
                    {
                        foreach (JsonProperty tfmProp in targets.EnumerateObject())
                        {
                            foreach (JsonProperty pkgProp in tfmProp.Value.EnumerateObject())
                            {
                                if (!libraryPaths.TryGetValue(pkgProp.Name, out string? pkgRelPath))
                                {
                                    continue;
                                }

                                foreach (string section in new[] { "compile", "runtime" })
                                {
                                    if (!pkgProp.Value.TryGetProperty(section, out JsonElement sectionEl) ||
                                        sectionEl.ValueKind != JsonValueKind.Object)
                                    {
                                        continue;
                                    }

                                    foreach (JsonProperty assetProp in sectionEl.EnumerateObject())
                                    {
                                        string assetRel = assetProp.Name.Replace('/', Path.DirectorySeparatorChar);
                                        if (!assetRel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                                        {
                                            continue;
                                        }

                                        foreach (string root in packageRoots)
                                        {
                                            string fullAssetPath = Path.Combine(root, pkgRelPath, assetRel);
                                            string? assetDir = Path.GetDirectoryName(fullAssetPath);
                                            if (!string.IsNullOrEmpty(assetDir) && Directory.Exists(assetDir))
                                            {
                                                dirs.Add(assetDir!);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Fall back to environment/default NuGet paths below
                }
            }

            string? envNuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
            if (!string.IsNullOrWhiteSpace(envNuget) && Directory.Exists(envNuget))
            {
                packageRoots.Add(envNuget);
            }

            string userNuget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
            if (Directory.Exists(userNuget))
            {
                packageRoots.Add(userNuget);
            }

            foreach (string root in packageRoots)
            {
                AddPackageLibDirs(dirs, root, "harmonyx", "net45");
                AddPackageLibDirs(dirs, root, "bepinex.baselib", "net35");
                AddPackageLibDirs(dirs, root, "bepinex.core", "net35");
                AddPackageLibDirs(dirs, root, "jotunnlib", "net462");
            }

            return dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static void AddPackageLibDirs(List<string> dirs, string packageRoot, string packageId, string tfm)
        {
            string pkgDir = Path.Combine(packageRoot, packageId);
            if (!Directory.Exists(pkgDir))
            {
                return;
            }

            foreach (string versionDir in Directory.GetDirectories(pkgDir))
            {
                string libDir = Path.Combine(versionDir, "lib", tfm);
                if (Directory.Exists(libDir))
                {
                    dirs.Add(libDir);
                }
            }
        }

        private static string? TryFindStringArg0Literal(
            Mono.Collections.Generic.Collection<Instruction> instrs,
            int callIndex,
            int paramCount)
        {
            // For ZDO.Set(string key, T value): typically arg0 (ldstr) is immediately before arg1 (value load/eval)
            // Walk back up to 8 instructions stopping at branch targets or prior calls that return void.
            int lowerBound = Math.Max(0, callIndex - 8);
            for (int j = callIndex - 1; j >= lowerBound; j--)
            {
                Instruction prev = instrs[j];
                if (prev.OpCode == OpCodes.Ldstr && prev.Operand is string s)
                {
                    // Avoid picking up a string value parameter if ZDO.Set(string, string) has two ldstrs:
                    // if there is another ldstr immediately before j, pick the earlier one as arg0 (key).
                    if (paramCount >= 2 && j > lowerBound && instrs[j - 1].OpCode == OpCodes.Ldstr && instrs[j - 1].Operand is string earlier)
                    {
                        return earlier;
                    }
                    return s;
                }

                if (prev.OpCode == OpCodes.Ret || prev.OpCode == OpCodes.Throw || prev.OpCode == OpCodes.Br || prev.OpCode == OpCodes.Br_S)
                {
                    break;
                }
            }

            return null;
        }

        private static bool ImplementsInterface(TypeDefinition type, string interfaceName)
        {
            var current = type;
            while (current != null)
            {
                foreach (var iface in current.Interfaces)
                {
                    if (string.Equals(iface.InterfaceType.Name, interfaceName, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                if (current.BaseType == null || current.BaseType.Scope != current.Module)
                {
                    return false;
                }
                current = current.BaseType.Resolve();
            }
            return false;
        }

        private static MethodDefinition? FindMethodInTypeHierarchy(TypeDefinition type, string methodName, int paramCount)
        {
            var current = type;
            while (current != null)
            {
                var found = current.Methods.FirstOrDefault(m =>
                    string.Equals(m.Name, methodName, StringComparison.Ordinal) &&
                    m.Parameters.Count == paramCount);
                if (found != null)
                {
                    return found;
                }
                if (current.BaseType == null || current.BaseType.Scope != current.Module)
                {
                    return null;
                }
                current = current.BaseType.Resolve();
            }
            return null;
        }

        private static IEnumerable<TypeDefinition> CollectAllTypes(ModuleDefinition module)
        {
            foreach (var type in module.Types)
            {
                yield return type;
                foreach (var nested in CollectNestedTypes(type))
                {
                    yield return nested;
                }
            }
        }

        private static IEnumerable<TypeDefinition> CollectNestedTypes(TypeDefinition parent)
        {
            foreach (var nested in parent.NestedTypes)
            {
                yield return nested;
                foreach (var deeper in CollectNestedTypes(nested))
                {
                    yield return deeper;
                }
            }
        }

        private static bool HasAttribute(ICustomAttributeProvider provider, string fullName)
        {
            return provider.HasCustomAttributes &&
                   provider.CustomAttributes.Any(a => a.AttributeType.FullName == fullName);
        }

        private static List<HarmonyPatchSpec> GetHarmonyPatchSpecs(Mono.Collections.Generic.Collection<CustomAttribute> attrs)
        {
            var specs = new List<HarmonyPatchSpec>();
            foreach (var attr in attrs)
            {
                if (attr.AttributeType.FullName != "HarmonyLib.HarmonyPatch")
                {
                    continue;
                }

                var spec = new HarmonyPatchSpec();
                var ctorParams = attr.Constructor.Parameters;
                int stringCount = ctorParams.Count(p => p.ParameterType.FullName == "System.String");

                for (int i = 0; i < attr.ConstructorArguments.Count && i < ctorParams.Count; i++)
                {
                    string paramType = ctorParams[i].ParameterType.FullName;
                    string paramName = ctorParams[i].Name;
                    object val = attr.ConstructorArguments[i].Value;

                    switch (paramType)
                    {
                        case "System.Type":
                            spec.DeclaringType = val as TypeReference;
                            break;

                        case "System.String":
                            if (stringCount >= 2 && (paramName == "typeName" || i == 0))
                            {
                                spec.DeclaringTypeName = val as string;
                            }
                            else
                            {
                                spec.MethodName = val as string;
                            }
                            break;

                        case "HarmonyLib.MethodType":
                            if (val is int mt)
                            {
                                spec.MethodType = mt;
                            }
                            break;

                        case "System.Type[]":
                            if (val is CustomAttributeArgument[] typeArgs)
                            {
                                spec.ArgumentTypes = typeArgs.Select(a => (TypeReference)a.Value).ToArray();
                            }
                            break;

                        case "HarmonyLib.ArgumentType[]":
                            if (val is CustomAttributeArgument[] varArgs)
                            {
                                spec.ArgumentVariations = varArgs.Select(a => (int)a.Value).ToArray();
                            }
                            break;
                    }
                }

                foreach (var prop in attr.Properties)
                {
                    if (prop.Name.Equals("declaringType", StringComparison.OrdinalIgnoreCase) && prop.Argument.Value is TypeReference tr)
                    {
                        spec.DeclaringType = tr;
                    }
                    else if (prop.Name.Equals("methodName", StringComparison.OrdinalIgnoreCase) && prop.Argument.Value is string mn)
                    {
                        spec.MethodName = mn;
                    }
                    else if (prop.Name.Equals("methodType", StringComparison.OrdinalIgnoreCase) && prop.Argument.Value is int mt)
                    {
                        spec.MethodType = mt;
                    }
                    else if (prop.Name.Equals("argumentTypes", StringComparison.OrdinalIgnoreCase) && prop.Argument.Value is CustomAttributeArgument[] ats)
                    {
                        spec.ArgumentTypes = ats.Select(a => (TypeReference)a.Value).ToArray();
                    }
                }

                specs.Add(spec);
            }

            return specs;
        }

        private static HarmonyPatchSpec? MergeSpecs(List<HarmonyPatchSpec> specs)
        {
            if (specs.Count == 0)
            {
                return null;
            }

            var merged = new HarmonyPatchSpec();
            foreach (var s in specs)
            {
                merged.MergeFrom(s);
            }
            return merged;
        }

        private static TypeDefinition? ResolveTargetType(
            HarmonyPatchSpec spec,
            string managedDir,
            ValheimAssemblyResolver resolver,
            List<string> errors,
            string context)
        {
            if (spec.DeclaringType != null)
            {
                var unwrapped = UnwrapTypeSpec(spec.DeclaringType);
                var resolved = unwrapped.Resolve();
                if (resolved == null)
                {
                    errors.Add($"{context}: Could not resolve target type '{spec.DeclaringType.FullName}'.");
                }
                return resolved!;
            }

            if (!string.IsNullOrEmpty(spec.DeclaringTypeName))
            {
                foreach (var asmName in new[] { "assembly_valheim", "assembly_utils", "assembly_guiutils" })
                {
                    var asmPath = Path.Combine(managedDir, asmName + ".dll");
                    if (!File.Exists(asmPath)) continue;
                    var asm = resolver.Resolve(new AssemblyNameReference(asmName, new Version(0, 0, 0, 0)));
                    var found = asm?.MainModule.GetType(spec.DeclaringTypeName!.Replace('+', '/'));
                    if (found != null)
                    {
                        return found;
                    }
                }
                errors.Add($"{context}: Could not resolve target type by name '{spec.DeclaringTypeName}'.");
            }

            return null;
        }

        private static MethodDefinition? ResolveTargetMethod(
            TypeDefinition targetType,
            HarmonyPatchSpec spec,
            List<string> errors,
            string context)
        {
            int methodType = spec.MethodType ?? 0;
            string? searchName = methodType switch
            {
                1 => "get_" + spec.MethodName,
                2 => "set_" + spec.MethodName,
                3 => ".ctor",
                4 => ".cctor",
                _ => spec.MethodName
            };

            if (string.IsNullOrEmpty(searchName))
            {
                errors.Add($"{context}: HarmonyPatch on '{targetType.FullName}' is missing MethodName (MethodType={methodType}).");
                return null;
            }

            var candidates = FindMethodsInHierarchy(targetType, searchName!);
            if (candidates.Count == 0 && methodType == 1)
            {
                var prop = targetType.Properties.FirstOrDefault(p => p.Name == spec.MethodName);
                if (prop?.GetMethod != null) candidates.Add(prop.GetMethod);
            }
            else if (candidates.Count == 0 && methodType == 2)
            {
                var prop = targetType.Properties.FirstOrDefault(p => p.Name == spec.MethodName);
                if (prop?.SetMethod != null) candidates.Add(prop.SetMethod);
            }

            if (candidates.Count == 0)
            {
                errors.Add($"{context}: Method '{targetType.FullName}.{searchName}' not found in Valheim 1.0 assemblies.");
                return null;
            }

            if (spec.ArgumentTypes != null)
            {
                var matched = candidates.Where(m => ParametersMatch(m, spec.ArgumentTypes, spec.ArgumentVariations)).ToList();
                if (matched.Count == 0)
                {
                    string sigList = string.Join(", ", spec.ArgumentTypes.Select(t => t.FullName));
                    string available = string.Join("; ", candidates.Select(c =>
                        $"({string.Join(", ", c.Parameters.Select(p => p.ParameterType.FullName))})"));
                    errors.Add($"{context}: Overload '{targetType.FullName}.{searchName}({sigList})' not found. Available: [{available}]");
                    return null;
                }
                return matched[0];
            }

            if (candidates.Count > 1)
            {
                string available = string.Join("; ", candidates.Select(c =>
                    $"({string.Join(", ", c.Parameters.Select(p => p.ParameterType.FullName))})"));
                errors.Add($"{context}: Ambiguous [HarmonyPatch] on overloaded '{targetType.FullName}.{searchName}' — must specify explicit Type[]. Available: [{available}]");
                return null;
            }

            return candidates[0];
        }

        private static List<MethodDefinition> FindMethodsInHierarchy(TypeDefinition type, string methodName)
        {
            var current = type;
            while (current != null)
            {
                var declared = current.Methods.Where(m => m.Name == methodName).ToList();
                if (declared.Count > 0)
                {
                    return declared;
                }
                current = current.BaseType?.Resolve();
            }
            return new List<MethodDefinition>();
        }

        private static bool ParametersMatch(MethodDefinition candidate, TypeReference[] argTypes, int[]? argVariations)
        {
            if (candidate.Parameters.Count != argTypes.Length)
            {
                return false;
            }

            for (int i = 0; i < argTypes.Length; i++)
            {
                var paramType = candidate.Parameters[i].ParameterType;
                string expectedName = NormalizeTypeName(argTypes[i].FullName);
                int variation = argVariations != null && i < argVariations.Length ? argVariations[i] : 0;

                if (variation == 1 || variation == 2)
                {
                    if (paramType is not ByReferenceType byRef)
                    {
                        return false;
                    }
                    if (NormalizeTypeName(byRef.ElementType.FullName) != expectedName)
                    {
                        return false;
                    }
                }
                else if (variation == 3)
                {
                    if (paramType is not PointerType ptr)
                    {
                        return false;
                    }
                    if (NormalizeTypeName(ptr.ElementType.FullName) != expectedName)
                    {
                        return false;
                    }
                }
                else
                {
                    if (NormalizeTypeName(paramType.FullName) != expectedName)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static void ValidateHandlerSignature(
            MethodDefinition handler,
            TypeDefinition targetType,
            MethodDefinition targetMethod,
            bool isPrefix,
            bool isPostfix,
            bool isFinalizer,
            List<string> errors)
        {
            string context = $"{handler.DeclaringType.FullName}.{handler.Name} -> {targetType.FullName}.{targetMethod.Name}";

            if (isPrefix)
            {
                if (handler.ReturnType.FullName != "System.Void" && handler.ReturnType.FullName != "System.Boolean")
                {
                    errors.Add($"{context}: Prefix return type must be void or bool, found '{handler.ReturnType.FullName}'.");
                }
            }
            else if (isFinalizer)
            {
                if (handler.ReturnType.FullName != "System.Void" && handler.ReturnType.FullName != "System.Exception")
                {
                    errors.Add($"{context}: Finalizer return type must be void or Exception, found '{handler.ReturnType.FullName}'.");
                }
            }
            else if (isPostfix)
            {
                if (handler.ReturnType.FullName != "System.Void")
                {
                    if (targetMethod.ReturnType.FullName == "System.Void")
                    {
                        errors.Add($"{context}: Postfix returns '{handler.ReturnType.FullName}' but target returns void.");
                    }
                    else if (!IsTypeCompatible(targetMethod.ReturnType, handler.ReturnType))
                    {
                        errors.Add($"{context}: Postfix passthrough return type '{handler.ReturnType.FullName}' does not match target '{targetMethod.ReturnType.FullName}'.");
                    }
                }
            }

            foreach (var p in handler.Parameters)
            {
                TypeReference pType = UnwrapByRef(p.ParameterType);

                switch (p.Name)
                {
                    case "__instance":
                        if (targetMethod.IsStatic)
                        {
                            errors.Add($"{context}: '__instance' cannot be used on static target method.");
                        }
                        else if (!IsInstanceTypeCompatible(targetType, pType))
                        {
                            errors.Add($"{context}: '__instance' type '{pType.FullName}' is incompatible with '{targetType.FullName}'.");
                        }
                        break;

                    case "__result":
                        if (targetMethod.ReturnType.FullName == "System.Void")
                        {
                            errors.Add($"{context}: '__result' cannot be used on void target method.");
                        }
                        else if (!IsTypeCompatible(targetMethod.ReturnType, pType))
                        {
                            errors.Add($"{context}: '__result' type '{pType.FullName}' is incompatible with target return type '{targetMethod.ReturnType.FullName}'.");
                        }
                        break;

                    case "__state":
                        break;

                    case "__exception":
                        if (!isFinalizer)
                        {
                            errors.Add($"{context}: '__exception' is only valid on [HarmonyFinalizer].");
                        }
                        else if (pType.FullName != "System.Exception" && pType.FullName != "System.Object")
                        {
                            errors.Add($"{context}: '__exception' must be System.Exception, found '{pType.FullName}'.");
                        }
                        break;

                    case "__originalMethod":
                        if (pType.FullName != "System.Reflection.MethodBase" && pType.FullName != "System.Object")
                        {
                            errors.Add($"{context}: '__originalMethod' must be MethodBase, found '{pType.FullName}'.");
                        }
                        break;

                    case "__args":
                        if (pType.FullName != "System.Object[]")
                        {
                            errors.Add($"{context}: '__args' must be object[], found '{pType.FullName}'.");
                        }
                        break;

                    case "__runOriginal":
                        if (pType.FullName != "System.Boolean")
                        {
                            errors.Add($"{context}: '__runOriginal' must be bool, found '{pType.FullName}'.");
                        }
                        break;

                    default:
                        if (p.Name.StartsWith("___", StringComparison.Ordinal))
                        {
                            string fieldName = p.Name.Substring(3);
                            var field = FindFieldInHierarchy(targetType, fieldName);
                            if (field == null)
                            {
                                errors.Add($"{context}: Harmony field injection '{p.Name}' could not find field '{fieldName}' on '{targetType.FullName}'.");
                            }
                            else if (!IsTypeCompatible(field.FieldType, pType))
                            {
                                errors.Add($"{context}: Harmony field injection '{p.Name}' type '{pType.FullName}' does not match '{field.FieldType.FullName}'.");
                            }
                        }
                        else
                        {
                            var targetParam = ResolveHarmonyMappedParameter(p, targetMethod);
                            if (targetParam == null)
                            {
                                string validNames = string.Join(", ", targetMethod.Parameters.Select(tp => $"{tp.ParameterType.Name} {tp.Name}"));
                                errors.Add($"{context}: Parameter '{p.Name}' does not exist on target method. Target params: [{validNames}]");
                            }
                            else
                            {
                                var targetParamType = UnwrapByRef(targetParam.ParameterType);
                                if (!IsTypeCompatible(targetParamType, pType))
                                {
                                    errors.Add($"{context}: Parameter '{p.Name}' type '{pType.FullName}' is incompatible with target parameter type '{targetParamType.FullName}'.");
                                }
                            }
                        }
                        break;
                }
            }
        }

        private static ParameterDefinition? ResolveHarmonyMappedParameter(ParameterDefinition handlerParam, MethodDefinition targetMethod)
        {
            if (handlerParam.HasCustomAttributes)
            {
                var argAttr = handlerParam.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == "HarmonyLib.HarmonyArgument");
                if (argAttr != null && argAttr.ConstructorArguments.Count > 0)
                {
                    var first = argAttr.ConstructorArguments[0].Value;
                    if (first is string mappedName)
                    {
                        return targetMethod.Parameters.FirstOrDefault(tp => tp.Name == mappedName);
                    }
                    if (first is int idx && idx >= 0 && idx < targetMethod.Parameters.Count)
                    {
                        return targetMethod.Parameters[idx];
                    }
                }
            }

            return targetMethod.Parameters.FirstOrDefault(tp => tp.Name == handlerParam.Name);
        }

        private static void ValidateTranspilerSignature(MethodDefinition handler, List<string> errors)
        {
            string context = $"{handler.DeclaringType.FullName}.{handler.Name}";
            if (!handler.ReturnType.FullName.StartsWith("System.Collections.Generic.IEnumerable`1", StringComparison.Ordinal))
            {
                errors.Add($"{context}: Transpiler must return IEnumerable<CodeInstruction>, found '{handler.ReturnType.FullName}'.");
            }
        }

        private static FieldDefinition? FindFieldInHierarchy(TypeDefinition type, string fieldName)
        {
            var current = type;
            while (current != null)
            {
                var found = current.Fields.FirstOrDefault(f => f.Name == fieldName);
                if (found != null)
                {
                    return found;
                }
                current = current.BaseType?.Resolve();
            }
            return null;
        }

        private static bool IsInstanceTypeCompatible(TypeDefinition targetType, TypeReference handlerInstanceType)
        {
            string hName = NormalizeTypeName(handlerInstanceType.FullName);
            if (hName == "System.Object")
            {
                return true;
            }

            var current = targetType;
            while (current != null)
            {
                if (NormalizeTypeName(current.FullName) == hName)
                {
                    return true;
                }
                current = current.BaseType?.Resolve();
            }
            return false;
        }

        private static bool IsTypeCompatible(TypeReference expected, TypeReference actual)
        {
            string expName = NormalizeTypeName(expected.FullName);
            string actName = NormalizeTypeName(actual.FullName);

            if (expName == actName || actName == "System.Object" || expName == "System.Object")
            {
                return true;
            }

            if (expected.IsGenericParameter || actual.IsGenericParameter)
            {
                return true;
            }

            var expDef = UnwrapTypeSpec(expected).Resolve();
            if (expDef != null)
            {
                var current = expDef;
                while (current != null)
                {
                    if (NormalizeTypeName(current.FullName) == actName)
                    {
                        return true;
                    }
                    if (current.Interfaces.Any(i => NormalizeTypeName(i.InterfaceType.FullName) == actName))
                    {
                        return true;
                    }
                    current = current.BaseType?.Resolve();
                }
            }

            return false;
        }

        private static TypeReference UnwrapByRef(TypeReference tr)
        {
            return tr is ByReferenceType byRef ? byRef.ElementType : tr;
        }

        private static TypeReference UnwrapTypeSpec(TypeReference tr)
        {
            while (tr is TypeSpecification spec)
            {
                tr = spec.ElementType;
            }
            return tr;
        }

        private static string NormalizeTypeName(string fullName)
        {
            return fullName.Replace('+', '/');
        }

        private static bool IsGameAssemblyScope(IMetadataScope? scope)
        {
            if (scope == null || string.IsNullOrEmpty(scope.Name))
            {
                return false;
            }

            string name = scope.Name;
            return name.StartsWith("assembly_", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("SoftReferenceableAssets", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Splatform", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Unity.TextMeshPro", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("UnityEngine", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("UnityEngine.", StringComparison.OrdinalIgnoreCase);
        }

        private static void VerifyTypeReference(
            TypeReference tr,
            string context,
            List<string> errors,
            HashSet<string> checkedSet)
        {
            if (tr == null || tr.IsGenericParameter)
            {
                return;
            }

            if (tr is GenericInstanceType git)
            {
                foreach (var ga in git.GenericArguments)
                {
                    VerifyTypeReference(ga, context, errors, checkedSet);
                }
            }

            var elem = UnwrapTypeSpec(tr);
            if (elem.IsGenericParameter || !IsGameAssemblyScope(elem.Scope))
            {
                return;
            }

            string key = $"T:{elem.Scope.Name}:{elem.FullName}";
            if (!checkedSet.Add(key))
            {
                return;
            }

            if (elem.Resolve() == null)
            {
                errors.Add($"Unresolved TypeReference '{elem.FullName}' (scope {elem.Scope.Name}) at {context}");
            }
        }

        private static void VerifyMethodReference(
            MethodReference mr,
            string context,
            List<string> errors,
            HashSet<string> checkedSet)
        {
            VerifyTypeReference(mr.DeclaringType, context, errors, checkedSet);
            VerifyTypeReference(mr.ReturnType, context, errors, checkedSet);
            foreach (var p in mr.Parameters)
            {
                VerifyTypeReference(p.ParameterType, context, errors, checkedSet);
            }

            if (mr is GenericInstanceMethod gim)
            {
                foreach (var ga in gim.GenericArguments)
                {
                    VerifyTypeReference(ga, context, errors, checkedSet);
                }
                mr = gim.ElementMethod;
            }

            if (mr.DeclaringType is ArrayType)
            {
                return;
            }

            var declElem = UnwrapTypeSpec(mr.DeclaringType);
            if (!IsGameAssemblyScope(declElem.Scope))
            {
                return;
            }

            string key = $"M:{declElem.Scope.Name}:{mr.FullName}";
            if (!checkedSet.Add(key))
            {
                return;
            }

            if (mr.Resolve() == null)
            {
                errors.Add($"Unresolved MethodReference '{mr.FullName}' at {context}");
            }
        }

        private static void VerifyFieldReference(
            FieldReference fr,
            string context,
            List<string> errors,
            HashSet<string> checkedSet)
        {
            VerifyTypeReference(fr.DeclaringType, context, errors, checkedSet);
            VerifyTypeReference(fr.FieldType, context, errors, checkedSet);

            var declElem = UnwrapTypeSpec(fr.DeclaringType);
            if (!IsGameAssemblyScope(declElem.Scope))
            {
                return;
            }

            string key = $"F:{declElem.Scope.Name}:{fr.FullName}";
            if (!checkedSet.Add(key))
            {
                return;
            }

            if (fr.Resolve() == null)
            {
                errors.Add($"Unresolved FieldReference '{fr.FullName}' at {context}");
            }
        }
    }
}
