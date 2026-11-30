using System.Linq;

namespace Tesserae.Monaco.Sample
{
    /// <summary>One language Monaco ships: the upstream definitions folder it comes from, its id, and a snippet.</summary>
    public sealed class LanguageCase
    {
        public LanguageCase(string folder, string id, string snippet)
        {
            Folder  = folder;
            Id      = id;
            Snippet = snippet;
        }

        /// <summary>The folder under <c>src/languages/definitions</c> in microsoft/monaco-editor.</summary>
        public string Folder  { get; }

        public string Id      { get; }

        /// <summary>A few lines that make the grammar produce at least two kinds of token.</summary>
        public string Snippet { get; }
    }

    /// <summary>
    /// Every language registered by Monaco's <c>src/languages/definitions</c> as of the pinned
    /// monaco-editor (81 folders, 89 ids - some folders register more than one), plus the two that
    /// come from Monaco's language services rather than a Monarch definition (json, and plaintext,
    /// which has no grammar). When the pin moves, compare <c>ls node_modules/monaco-editor/esm/vs/languages/definitions</c>
    /// with <see cref="Folders"/> and add the new ones here: the All Languages page fails a language
    /// Monaco registers but this list does not know.
    /// </summary>
    public static class LanguageCatalog
    {
        public static readonly LanguageCase[] All =
        {
            new LanguageCase("abap",             "abap",             "REPORT zhello.\n* A comment\nDATA lv_text TYPE string VALUE 'Hello'.\nWRITE lv_text."),
            new LanguageCase("apex",             "apex",             "public class Greeter {\n    // A comment\n    public static String greet() { return 'Hello'; }\n}"),
            new LanguageCase("azcli",            "azcli",            "# A comment\naz group create --name demo --location westeurope"),
            new LanguageCase("bat",              "bat",              "@echo off\nREM A comment\nset greeting=Hello\necho %greeting%"),
            new LanguageCase("bicep",            "bicep",            "// A comment\nparam location string = 'westeurope'\nresource sa 'Microsoft.Storage/storageAccounts@2023-01-01' = {\n  name: 'demo'\n}"),
            new LanguageCase("cameligo",         "cameligo",         "(* A comment *)\nlet greeting : string = \"Hello\"\nlet add (a, b : int * int) : int = a + b"),
            new LanguageCase("clojure",          "clojure",          "; A comment\n(defn greet [name]\n  (str \"Hello, \" name))"),
            new LanguageCase("coffee",           "coffeescript",     "# A comment\ngreet = (name) -> \"Hello, #{name}\"\nif ready then greet 'world'"),
            new LanguageCase("cpp",              "c",                "#include <stdio.h>\n/* A comment */\nint main(void) {\n    return printf(\"Hello\\n\");\n}"),
            new LanguageCase("cpp",              "cpp",              "#include <string>\n// A comment\nclass Greeter {\npublic:\n    std::string greet() const { return \"Hello\"; }\n};"),
            new LanguageCase("csharp",           "csharp",           "// A comment\npublic sealed class Greeter\n{\n    public string Greet() => \"Hello\";\n}"),
            new LanguageCase("csp",              "csp",              "default-src 'self'; script-src 'self' https://cdn.example.com; img-src 'self' data:"),
            new LanguageCase("css",              "css",              "/* A comment */\nbody {\n  color: #333;\n  margin: 0 auto;\n}"),
            new LanguageCase("cypher",           "cypher",           "// A comment\nMATCH (p:Person {name: 'Ada'})-[:KNOWS]->(f)\nRETURN f.name LIMIT 10"),
            new LanguageCase("dart",             "dart",             "// A comment\nclass Greeter {\n  String greet() => 'Hello';\n}"),
            new LanguageCase("dockerfile",       "dockerfile",       "# A comment\nFROM mcr.microsoft.com/dotnet/aspnet:10.0\nCOPY . /app\nENTRYPOINT [\"dotnet\", \"app.dll\"]"),
            new LanguageCase("ecl",              "ecl",              "// A comment\nPerson := RECORD\n  STRING20 name;\nEND;\nOUTPUT('Hello');"),
            new LanguageCase("elixir",           "elixir",           "# A comment\ndefmodule Greeter do\n  def greet(name), do: \"Hello, #{name}\"\nend"),
            new LanguageCase("flow9",            "flow9",            "// A comment\nimport runtime;\nmain() {\n    println(\"Hello\");\n}"),
            new LanguageCase("freemarker2",      "freemarker2",                                  "<#-- A comment -->\n<#if user??>Hello ${user.name}!</#if>"),
            new LanguageCase("freemarker2",      "freemarker2.tag-angle.interpolation-dollar",   "<#-- A comment -->\n<#if user??>Hello ${user.name}!</#if>"),
            new LanguageCase("freemarker2",      "freemarker2.tag-bracket.interpolation-dollar", "[#-- A comment --]\n[#if user??]Hello ${user.name}![/#if]"),
            new LanguageCase("freemarker2",      "freemarker2.tag-angle.interpolation-bracket",  "<#-- A comment -->\n<#if user??>Hello [=user.name]!</#if>"),
            new LanguageCase("freemarker2",      "freemarker2.tag-bracket.interpolation-bracket","[#-- A comment --]\n[#if user??]Hello [=user.name]![/#if]"),
            new LanguageCase("freemarker2",      "freemarker2.tag-auto.interpolation-dollar",    "<#-- A comment -->\n<#if user??>Hello ${user.name}!</#if>"),
            new LanguageCase("freemarker2",      "freemarker2.tag-auto.interpolation-bracket",   "<#-- A comment -->\n<#if user??>Hello [=user.name]!</#if>"),
            new LanguageCase("fsharp",           "fsharp",           "// A comment\nlet greet name = sprintf \"Hello, %s\" name\nprintfn \"%s\" (greet \"world\")"),
            new LanguageCase("go",               "go",               "// A comment\npackage main\n\nfunc main() {\n\tprintln(\"Hello\")\n}"),
            new LanguageCase("graphql",          "graphql",          "# A comment\nquery Hero($id: ID!) {\n  hero(id: $id) { name }\n}"),
            new LanguageCase("handlebars",       "handlebars",       "{{!-- A comment --}}\n<p>{{#if user}}Hello {{user.name}}{{/if}}</p>"),
            new LanguageCase("hcl",              "hcl",              "# A comment\nresource \"aws_s3_bucket\" \"demo\" {\n  bucket = \"demo-bucket\"\n  count  = 2\n}"),
            new LanguageCase("html",             "html",             "<!-- A comment -->\n<div class=\"greeting\">Hello</div>"),
            new LanguageCase("ini",              "ini",              "; A comment\n[server]\nport = 8080\nname = \"demo\""),
            new LanguageCase("java",             "java",             "// A comment\npublic class Greeter {\n    public String greet() { return \"Hello\"; }\n}"),
            new LanguageCase("javascript",       "javascript",       "// A comment\nconst greet = (name) => `Hello, ${name}`;\nexport default greet;"),
            new LanguageCase("julia",            "julia",            "# A comment\nfunction greet(name)\n    return \"Hello, $name\"\nend"),
            new LanguageCase("kotlin",           "kotlin",           "// A comment\nfun greet(name: String): String = \"Hello, $name\""),
            new LanguageCase("less",             "less",             "// A comment\n@primary: #0078d4;\n.button { color: @primary; }"),
            new LanguageCase("lexon",            "lexon",            "LEX Paid Escrow.\nLEXON: 0.2.12\n\"Payer\" is a person.\nThe Payer pays an Amount into escrow."),
            new LanguageCase("liquid",           "liquid",           "{% comment %}A comment{% endcomment %}\n{% if user %}Hello {{ user.name | upcase }}{% endif %}"),
            new LanguageCase("lua",              "lua",              "-- A comment\nlocal function greet(name)\n  return \"Hello, \" .. name\nend"),
            new LanguageCase("m3",               "m3",               "(* A comment *)\nMODULE Main;\nIMPORT IO;\nBEGIN\n  IO.Put(\"Hello\\n\");\nEND Main."),
            new LanguageCase("markdown",         "markdown",         "# A heading\n\nSome **bold** text and `code`.\n\n- a list item"),
            new LanguageCase("mdx",              "mdx",              "import { Chart } from './chart'\n\n# A heading\n\n<Chart year={2026} />"),
            new LanguageCase("mips",             "mips",             "# A comment\n.data\nmsg: .asciiz \"Hello\"\n.text\nmain: li $v0, 4"),
            new LanguageCase("msdax",            "msdax",            "// A comment\nTotal Sales = SUMX ( Sales, Sales[Quantity] * 2 )"),
            new LanguageCase("mysql",            "mysql",            "-- A comment\nSELECT name, COUNT(*) FROM people WHERE age > 30 GROUP BY name;"),
            new LanguageCase("objective-c",      "objective-c",      "// A comment\n#import <Foundation/Foundation.h>\n@interface Greeter : NSObject\n- (NSString *)greet;\n@end"),
            new LanguageCase("pascal",           "pascal",           "{ A comment }\nprogram Hello;\nbegin\n  WriteLn('Hello');\nend."),
            new LanguageCase("pascaligo",        "pascaligo",        "// A comment\nfunction add (const a : int; const b : int) : int is a + b\nconst greeting : string = \"Hello\""),
            new LanguageCase("perl",             "perl",             "# A comment\nmy $name = 'world';\nprint \"Hello, $name\\n\";"),
            new LanguageCase("pgsql",            "pgsql",            "-- A comment\nSELECT name FROM people WHERE created_at > now() - interval '1 day';"),
            new LanguageCase("php",              "php",              "<?php\n// A comment\nfunction greet($name) { return \"Hello, $name\"; }\n?>"),
            new LanguageCase("pla",              "pla",              "# A comment\n.i 2\n.o 1\n.ilb a b\n01 1\n10 1\n.e"),
            new LanguageCase("postiats",         "postiats",         "// A comment\nimplement main0 () = println! (\"Hello\")\nval x: int = 42"),
            new LanguageCase("powerquery",       "powerquery",       "// A comment\nlet\n    Source = \"Hello\",\n    Count = 42\nin\n    Source"),
            new LanguageCase("powershell",       "powershell",       "# A comment\nfunction Get-Greeting($Name) {\n    return \"Hello, $Name\"\n}"),
            new LanguageCase("protobuf",         "proto",            "// A comment\nsyntax = \"proto3\";\nmessage Person {\n  string name = 1;\n}"),
            new LanguageCase("pug",              "pug",              "//- A comment\ndiv.greeting\n  p Hello #{name}\n  a(href=\"/\") Home"),
            new LanguageCase("python",           "python",           "# A comment\ndef greet(name: str) -> str:\n    return f\"Hello, {name}\""),
            new LanguageCase("qsharp",           "qsharp",           "// A comment\nnamespace Demo {\n    operation Hello() : Unit {\n        Message(\"Hello\");\n    }\n}"),
            new LanguageCase("r",                "r",                "# A comment\ngreet <- function(name) {\n  paste(\"Hello,\", name)\n}"),
            new LanguageCase("razor",            "razor",            "@* A comment *@\n@if (User != null)\n{\n    <p>Hello @User.Name</p>\n}"),
            new LanguageCase("redis",            "redis",            "SET greeting \"Hello\"\nEXPIRE greeting 60\nGET greeting"),
            new LanguageCase("redshift",         "redshift",         "-- A comment\nSELECT name, COUNT(*) FROM people GROUP BY name ORDER BY 2 DESC;"),
            new LanguageCase("restructuredtext", "restructuredtext", "A heading\n=========\n\nSome **bold** text and ``code``.\n\n.. note:: A directive."),
            new LanguageCase("ruby",             "ruby",             "# A comment\ndef greet(name)\n  \"Hello, #{name}\"\nend"),
            new LanguageCase("rust",             "rust",             "// A comment\nfn greet(name: &str) -> String {\n    format!(\"Hello, {}\", name)\n}"),
            new LanguageCase("sb",               "sb",               "' A comment\nTextWindow.WriteLine(\"Hello\")\nFor i = 1 To 10\nEndFor"),
            new LanguageCase("scala",            "scala",            "// A comment\nobject Greeter {\n  def greet(name: String): String = s\"Hello, $name\"\n}"),
            new LanguageCase("scheme",           "scheme",           "; A comment\n(define (greet name)\n  (string-append \"Hello, \" name))"),
            new LanguageCase("scss",             "scss",             "// A comment\n$primary: #0078d4;\n.button { color: $primary; &:hover { opacity: 0.8; } }"),
            new LanguageCase("shell",            "shell",            "#!/bin/bash\n# A comment\nname=\"world\"\necho \"Hello, $name\""),
            new LanguageCase("solidity",         "sol",              "// A comment\npragma solidity ^0.8.0;\ncontract Greeter {\n    string public greeting = \"Hello\";\n}"),
            new LanguageCase("sophia",           "aes",              "// A comment\ncontract Greeter =\n  entrypoint greet() : string = \"Hello\""),
            new LanguageCase("sparql",           "sparql",           "# A comment\nSELECT ?name WHERE {\n  ?person <http://xmlns.com/foaf/0.1/name> ?name .\n} LIMIT 10"),
            new LanguageCase("sql",              "sql",              "-- A comment\nSELECT name FROM people WHERE age > 30 ORDER BY name;"),
            new LanguageCase("st",               "st",               "(* A comment *)\nPROGRAM Main\nVAR\n  counter : INT := 0;\nEND_VAR\nEND_PROGRAM"),
            new LanguageCase("swift",            "swift",            "// A comment\nfunc greet(_ name: String) -> String {\n    return \"Hello, \\(name)\"\n}"),
            new LanguageCase("systemverilog",    "systemverilog",    "// A comment\nmodule counter(input logic clk, output logic [7:0] q);\n  always_ff @(posedge clk) q <= q + 8'd1;\nendmodule"),
            new LanguageCase("systemverilog",    "verilog",          "// A comment\nmodule counter(input clk, output reg [7:0] q);\n  always @(posedge clk) q <= q + 1;\nendmodule"),
            new LanguageCase("tcl",              "tcl",              "# A comment\nproc greet {name} {\n    return \"Hello, $name\"\n}"),
            new LanguageCase("twig",             "twig",             "{# A comment #}\n{% if user %}Hello {{ user.name|upper }}{% endif %}"),
            new LanguageCase("typescript",       "typescript",       "// A comment\nexport function greet(name: string): string {\n    return `Hello, ${name}`;\n}"),
            new LanguageCase("typespec",         "typespec",         "// A comment\nmodel Person {\n  name: string;\n  age?: int32;\n}"),
            new LanguageCase("vb",               "vb",               "' A comment\nPublic Function Greet(name As String) As String\n    Return \"Hello, \" & name\nEnd Function"),
            new LanguageCase("wgsl",             "wgsl",             "// A comment\n@fragment\nfn main() -> @location(0) vec4<f32> {\n    return vec4<f32>(1.0, 0.0, 0.0, 1.0);\n}"),
            new LanguageCase("xml",              "xml",              "<?xml version=\"1.0\"?>\n<!-- A comment -->\n<greeting lang=\"en\">Hello</greeting>"),
            new LanguageCase("yaml",             "yaml",             "# A comment\nserver:\n  port: 8080\n  name: \"demo\""),

            // Not from src/languages/definitions: json is registered by Monaco's JSON language service.
            new LanguageCase(null,               "json",             "{\n  \"name\": \"demo\",\n  \"port\": 8080,\n  \"enabled\": true\n}"),
        };

        /// <summary>The upstream definitions folders the list covers.</summary>
        public static string[] Folders => All.Where(c => c.Folder is object).Select(c => c.Folder).Distinct().ToArray();

        /// <summary>Languages Monaco registers that have no grammar, so a test must not expect tokens from them.</summary>
        public static readonly string[] WithoutGrammar = { "plaintext" };
    }
}
