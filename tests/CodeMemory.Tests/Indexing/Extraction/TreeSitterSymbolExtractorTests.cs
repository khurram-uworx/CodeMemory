using CodeMemory.Indexing.Extraction;
using CodeMemory.Indexing.Parsing;
using Microsoft.Extensions.Logging.Abstractions;

namespace CodeMemory.Tests.Indexing.Extraction;

public sealed class TreeSitterSymbolExtractorTests
{
    static readonly string tempDir = Path.GetTempPath();

    static bool IsTreeSitterAvailable()
    {
        try
        {
            using var parser = new TreeSitter.Parser(new TreeSitter.Language("TypeScript"));
            return true;
        }
        catch
        {
            return false;
        }
    }

    static async Task<(IReadOnlyList<Symbol> Symbols, ParseResult Result)> ExtractFromCode(
        string code, string extension)
    {
        var parser = new TreeSitterParser(NullLogger<TreeSitterParser>.Instance);
        var extractor = new TreeSitterSymbolExtractor(NullLogger<TreeSitterSymbolExtractor>.Instance);
        var path = Path.Combine(tempDir, $"{Guid.NewGuid()}{extension}");
        try
        {
            await File.WriteAllTextAsync(path, code);
            var result = await parser.ParseAsync(path);
            Assert.That(result, Is.Not.Null);
            var symbols = extractor.Extract(result!, path);
            return (symbols, result!);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task Extract_TypeScript_ContainsClassAndInterface()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class MyClass { }
            interface MyInterface { }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        Assert.That(symbols.Any(s => s.Name == "MyClass" && s.Kind == CodeSymbolKind.Class), Is.True);
        Assert.That(symbols.Any(s => s.Name == "MyInterface" && s.Kind == CodeSymbolKind.Interface), Is.True);
    }

    [Test]
    public async Task Extract_TypeScript_ContainsFunctionAndVariable()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            function greet(name: string): void {}
            const version = 42;
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        Assert.That(symbols.Any(s => s.Name.StartsWith("greet") && s.Kind == CodeSymbolKind.Function), Is.True);
        Assert.That(symbols.Any(s => s.Name == "version" && s.Kind == CodeSymbolKind.Variable), Is.True);
    }

    [Test]
    public async Task Extract_TypeScript_NestedTypesHaveFullName()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Outer {
                innerMethod() {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("innerMethod"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.FullName, Is.EqualTo("Outer.innerMethod()"));
    }

    [Test]
    public async Task Extract_TypeScript_ExportModifierDetected()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            export class ExportedClass { }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        var cls = symbols.FirstOrDefault(s => s.Name == "ExportedClass");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.Modifiers, Does.Contain("export"));
    }

    [Test]
    public async Task Extract_JavaScript_ContainsClassAndFunction()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class MyClass { }
            function doStuff() {}
            """;

        var (symbols, _) = await ExtractFromCode(code, ".js");

        Assert.That(symbols.Any(s => s.Name == "MyClass" && s.Kind == CodeSymbolKind.Class), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("doStuff") && s.Kind == CodeSymbolKind.Function), Is.True);
    }

    [Test]
    public async Task Extract_Java_ContainsClassAndMethod()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            public class MyJavaClass {
                public void doSomething(String arg) {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".java");

        var cls = symbols.FirstOrDefault(s => s.Name == "MyJavaClass");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.Kind, Is.EqualTo(CodeSymbolKind.Class));

        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("doSomething"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.Kind, Is.EqualTo(CodeSymbolKind.Method));
    }

    [Test]
    public async Task Extract_Java_MethodHasSimpleName()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            public class MyJavaClass {
                public void doSomething(String arg) {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".java");

        var method = symbols.First(s => s.SimpleName == "doSomething" && s.Kind == CodeSymbolKind.Method);
        Assert.That(method.SimpleName, Is.EqualTo("doSomething"));
        Assert.That(method.Name, Is.EqualTo("doSomething"));
    }

    [Test]
    public async Task Extract_Python_ContainsClassAndFunction()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class MyClass:
                def my_method(self):
                    pass

            def top_level():
                pass
            """;

        var (symbols, _) = await ExtractFromCode(code, ".py");

        var cls = symbols.FirstOrDefault(s => s.Name == "MyClass");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.Kind, Is.EqualTo(CodeSymbolKind.Class));

        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("my_method"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.Kind, Is.EqualTo(CodeSymbolKind.Method));

        var func = symbols.FirstOrDefault(s => s.Name.StartsWith("top_level"));
        Assert.That(func, Is.Not.Null);
        Assert.That(func!.Kind, Is.EqualTo(CodeSymbolKind.Function));
    }

    [Test]
    public async Task Extract_Python_NestedMethodHasFullName()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Outer:
                def inner_method(self):
                    pass
            """;

        var (symbols, _) = await ExtractFromCode(code, ".py");

        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("inner_method"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.FullName, Is.EqualTo("Outer.inner_method(self)"));
    }

    [Test]
    public async Task Extract_Python_LineRangesAreValid()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Foo:
                def bar(self):
                    pass
            """;

        var (symbols, _) = await ExtractFromCode(code, ".py");

        foreach (var sym in symbols)
        {
            Assert.That(sym.LineRange.End, Is.GreaterThanOrEqualTo(sym.LineRange.Start),
                $"Symbol {sym.FullName} has invalid line range");
        }
    }

    [Test]
    public async Task Extract_TypeScript_LineRangesAreValid()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Foo {
                bar() {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        foreach (var symbol in symbols)
        {
            Assert.That(symbol.LineRange.End, Is.GreaterThanOrEqualTo(symbol.LineRange.Start),
                $"Symbol {symbol.FullName} has invalid line range");
        }
    }

    [Test]
    public async Task Extract_Go_ContainsTypeFunctionAndMethod()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            package main
            type Worker struct {}
            func TopLevel() {}
            func (w Worker) DoWork() {}
            """;

        var (symbols, _) = await ExtractFromCode(code, ".go");
        Assert.That(symbols.Any(s => s.Name == "Worker" && s.Kind == CodeSymbolKind.Class), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("TopLevel") && s.Kind == CodeSymbolKind.Function), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("DoWork") && s.Kind == CodeSymbolKind.Method), Is.True);
    }

    [Test]
    public async Task Extract_Rust_ContainsStructAndMethodInImpl()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            struct Worker;
            impl Worker {
                fn do_work(&self) {}
            }
            fn free_fn() {}
            """;

        var (symbols, _) = await ExtractFromCode(code, ".rs");
        Assert.That(symbols.Any(s => s.Name == "Worker" && s.Kind == CodeSymbolKind.Struct), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("do_work") && s.Kind == CodeSymbolKind.Method), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("free_fn") && s.Kind == CodeSymbolKind.Function), Is.True);
    }

    [Test]
    public async Task Extract_C_ContainsStructAndFunction()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            struct Worker { int id; };
            int run(void) { return 0; }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".c");
        Assert.That(symbols.Any(s => s.Name == "Worker" && s.Kind == CodeSymbolKind.Struct), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("run") && s.Kind == CodeSymbolKind.Function), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_ContainsClassAndFunction()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Worker {};
            int run() { return 0; }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        Assert.That(symbols.Any(s => s.Name == "Worker" && s.Kind == CodeSymbolKind.Class), Is.True);
        Assert.That(symbols.Any(s => s.Name.StartsWith("run") && s.Kind == CodeSymbolKind.Function), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_MethodInsideClass_IsMethod()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Worker {
                int run() { return 0; }
            };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("run"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.Kind, Is.EqualTo(CodeSymbolKind.Method));
        Assert.That(method.FullName, Is.EqualTo("Worker.run()"));
    }

    [Test]
    public async Task Extract_Cpp_MethodInsideStruct_IsMethod()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            struct Worker {
                int run() { return 0; }
            };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("run"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.Kind, Is.EqualTo(CodeSymbolKind.Method));
    }

    [Test]
    public async Task Extract_C_ContainsEnumAndUnion()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            enum Color { RED, GREEN, BLUE };
            union Data { int i; float f; };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".c");
        Assert.That(symbols.Any(s => s.Name == "Color" && s.Kind == CodeSymbolKind.Enum), Is.True);
        Assert.That(symbols.Any(s => s.Name == "Data" && s.Kind == CodeSymbolKind.Struct), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_ContainsNamespace()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            namespace MyNs {
                class Worker {};
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        Assert.That(symbols.Any(s => s.Name == "MyNs" && s.Kind == CodeSymbolKind.Module), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_MethodQualifiedByNamespace()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            namespace MyNs {
                class Worker {
                    int run() { return 0; }
                };
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("run"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.FullName, Is.EqualTo("MyNs.Worker.run()"));
    }

    [Test]
    public async Task Extract_Cpp_ContainsTypeAlias()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            using IntPtr = int*;
            typedef unsigned long ulong;
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        Assert.That(symbols.Any(s => s.Name == "IntPtr" && s.Kind == CodeSymbolKind.TypeAlias), Is.True);
        Assert.That(symbols.Any(s => s.Name == "ulong" && s.Kind == CodeSymbolKind.TypeAlias), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_ContainsTemplateClass()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            template<typename T>
            class Container {
                T value;
            public:
                T get() { return value; }
            };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        Assert.That(symbols.Any(s => s.Name == "Container" && s.Kind == CodeSymbolKind.Class), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_ContainsEnumAndUnion()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            enum Color { RED, GREEN, BLUE };
            union Data { int i; float f; };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        Assert.That(symbols.Any(s => s.Name == "Color" && s.Kind == CodeSymbolKind.Enum), Is.True);
        Assert.That(symbols.Any(s => s.Name == "Data" && s.Kind == CodeSymbolKind.Struct), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_HeaderWithCppKeywords_DetectedAsCpp()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            class Worker {
                int run() { return 0; }
            };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".h");
        Assert.That(symbols.Any(s => s.Name == "Worker" && s.Kind == CodeSymbolKind.Class), Is.True);
        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("run"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.Kind, Is.EqualTo(CodeSymbolKind.Method));
    }

    [Test]
    public async Task Extract_C_ContainsGlobalVariable()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            int global;
            int initialized = 42;
            static int counter;
            """;

        var (symbols, _) = await ExtractFromCode(code, ".c");
        Assert.That(symbols.Any(s => s.Name == "global" && s.Kind == CodeSymbolKind.Variable), Is.True);
        Assert.That(symbols.Any(s => s.Name == "initialized" && s.Kind == CodeSymbolKind.Variable), Is.True);
        var counter = symbols.FirstOrDefault(s => s.Name == "counter");
        Assert.That(counter, Is.Not.Null);
        Assert.That(counter!.Kind, Is.EqualTo(CodeSymbolKind.Variable));
        Assert.That(counter.Modifiers, Does.Contain("static"));
    }

    [Test]
    public async Task Extract_C_DoesNotIndexLocalVariables()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            int global;
            void func() {
                int local;
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".c");
        Assert.That(symbols.Any(s => s.Name == "global"), Is.True);
        Assert.That(symbols.Any(s => s.Name == "local"), Is.False);
    }

    [Test]
    public async Task Extract_C_ContainsPointerAndArrayGlobals()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            int* ptr;
            int buffer[256];
            """;

        var (symbols, _) = await ExtractFromCode(code, ".c");
        Assert.That(symbols.Any(s => s.Name == "ptr" && s.Kind == CodeSymbolKind.Variable), Is.True);
        Assert.That(symbols.Any(s => s.Name == "buffer" && s.Kind == CodeSymbolKind.Variable), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_ContainsGlobalVariable()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            int global;
            int initialized = 42;
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        Assert.That(symbols.Any(s => s.Name == "global" && s.Kind == CodeSymbolKind.Variable), Is.True);
        Assert.That(symbols.Any(s => s.Name == "initialized" && s.Kind == CodeSymbolKind.Variable), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_ContainsExternVariable()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            extern int external;
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var ext = symbols.FirstOrDefault(s => s.Name == "external");
        Assert.That(ext, Is.Not.Null);
        Assert.That(ext!.Kind, Is.EqualTo(CodeSymbolKind.Variable));
        Assert.That(ext.Modifiers, Does.Contain("extern"));
    }

    [Test]
    public async Task Extract_C_GlobalVariablesInHeader()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            int global;
            """;

        var (symbols, _) = await ExtractFromCode(code, ".h");
        Assert.That(symbols.Any(s => s.Name == "global" && s.Kind == CodeSymbolKind.Variable), Is.True);
    }

    [Test]
    public async Task Extract_Cpp_TemplateClass_HasTemplateModifier()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            template<typename T>
            class Container {
                T value;
            public:
                T get() { return value; }
            };
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var cls = symbols.FirstOrDefault(s => s.Name == "Container");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.Kind, Is.EqualTo(CodeSymbolKind.Class));
        Assert.That(cls.Modifiers, Does.Contain("template<typename T>"));
    }

    [Test]
    public async Task Extract_Cpp_TemplateFunction_HasTemplateModifier()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            template<typename T>
            T max(T a, T b) { return a > b ? a : b; }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var func = symbols.FirstOrDefault(s => s.Name.StartsWith("max"));
        Assert.That(func, Is.Not.Null);
        Assert.That(func!.Kind, Is.EqualTo(CodeSymbolKind.Function));
        Assert.That(func.Modifiers, Does.Contain("template<typename T>"));
    }

    [Test]
    public async Task Extract_Cpp_TemplateVariable_IsVariable()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            template<typename T>
            constexpr T pi = T(3.14159);
            """;

        var (symbols, _) = await ExtractFromCode(code, ".cpp");
        var pi = symbols.FirstOrDefault(s => s.Name == "pi");
        Assert.That(pi, Is.Not.Null);
        Assert.That(pi!.Kind, Is.EqualTo(CodeSymbolKind.Variable));
        Assert.That(pi.Modifiers, Does.Contain("constexpr"));
        Assert.That(pi.Modifiers, Does.Contain("template<typename T>"));
    }

    [Test]
    public async Task Extract_Java_PackageDeclaration_QualifiesFullNames()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            package uk.co.uworx.khoji.agile.internal.error;

            public class ServiceException {
                public void doSomething(String arg) {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".java");

        var cls = symbols.FirstOrDefault(s => s.Name == "ServiceException");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.FullName, Is.EqualTo("uk.co.uworx.khoji.agile.internal.error.ServiceException"));

        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("doSomething"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.FullName, Is.EqualTo("uk.co.uworx.khoji.agile.internal.error.ServiceException.doSomething(String arg)"));
    }

    [Test]
    public async Task Extract_Java_DefaultPackage_KeepsSimpleFullName()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            public class NoPackageClass {
                public void doSomething() {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".java");

        var cls = symbols.FirstOrDefault(s => s.Name == "NoPackageClass");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.FullName, Is.EqualTo("NoPackageClass"));
    }

    [Test]
    public async Task Extract_Java_NestedClass_QualifiedByPackageAndOuter()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            package uk.co.uworx.khoji.agile.internal.model;

            public class Outer {
                class Inner {
                    void run() {}
                }
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".java");

        var inner = symbols.FirstOrDefault(s => s.Name == "Inner");
        Assert.That(inner, Is.Not.Null);
        Assert.That(inner!.FullName, Is.EqualTo("uk.co.uworx.khoji.agile.internal.model.Outer.Inner"));
    }

    [Test]
    public async Task Extract_TypeScript_Namespace_QualifiesNestedTypes()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            namespace MyNs {
                export class Worker {
                    run() {}
                }
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        var cls = symbols.FirstOrDefault(s => s.Name == "Worker");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.FullName, Is.EqualTo("MyNs.Worker"));

        var method = symbols.FirstOrDefault(s => s.Name.StartsWith("run"));
        Assert.That(method, Is.Not.Null);
        Assert.That(method!.FullName, Is.EqualTo("MyNs.Worker.run()"));
    }

    [Test]
    public async Task Extract_TypeScript_Module_QualifiesNestedTypes()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            module Legacy {
                class OldWorker {}
            }
            """;

        var (symbols, _) = await ExtractFromCode(code, ".ts");

        var cls = symbols.FirstOrDefault(s => s.Name == "OldWorker");
        Assert.That(cls, Is.Not.Null);
        Assert.That(cls!.FullName, Is.EqualTo("Legacy.OldWorker"));
    }

    [Test]
    public async Task Extract_Kotlin_ContainsClassFunctionProperty()
    {
        Assume.That(IsTreeSitterAvailable(), "Tree-sitter native libraries not available");
        var code = """
            package com.example.demo

            class Greeter(val name: String) {
                fun greet(prefix: String): String {
                    return prefix + name
                }
            }

            fun topLevel(): Int = 1
            """;

        var parser = new TreeSitterParser(NullLogger<TreeSitterParser>.Instance);
        var extractor = new TreeSitterSymbolExtractor(NullLogger<TreeSitterSymbolExtractor>.Instance);
        var path = Path.Combine(tempDir, $"{Guid.NewGuid()}.kt");
        try
        {
            await File.WriteAllTextAsync(path, code);
            var result = await parser.ParseAsync(path);
            Assume.That(result, Is.Not.Null, "Kotlin tree-sitter grammar not available");
            var symbols = extractor.Extract(result!, path);

            Assert.That(symbols.Any(s => s.Name == "Greeter" && s.Kind == CodeSymbolKind.Class), Is.True);
            var method = symbols.FirstOrDefault(s => s.Name.StartsWith("greet"));
            Assert.That(method, Is.Not.Null);
            Assert.That(method!.Kind, Is.EqualTo(CodeSymbolKind.Method));
            Assert.That(method.FullName, Does.StartWith("com.example.demo.Greeter.greet"));
            Assert.That(symbols.Any(s => s.Name.StartsWith("topLevel") && s.Kind == CodeSymbolKind.Function), Is.True);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
