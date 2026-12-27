using System.Collections.Frozen;

namespace Shared.Tui.Files;

/// <summary>
/// The broad kinds of file that an extension says a file is. A file list colours the extension of a name by its category (see
/// <see cref="FileCategoryColors"/>). <see cref="Other"/> is an extension no category lists, and a name with no extension.
/// </summary>
public enum FileCategory
{
    /// <summary>An extension that no category lists, or no extension at all.</summary>
    Other,

    /// <summary>Scripts and programs.</summary>
    Script,

    /// <summary>Source code and markup.</summary>
    Code,

    /// <summary>Solution, project and build files.</summary>
    Project,

    /// <summary>Plain and marked-up text.</summary>
    Text,

    /// <summary>Binary documents, such as office files and e-books.</summary>
    Document,

    /// <summary>Data and configuration.</summary>
    Data,

    /// <summary>Images, audio, video and fonts.</summary>
    Media,

    /// <summary>Archives, packages and disk images.</summary>
    Archive,

    /// <summary>Build output, logs and temporary files.</summary>
    Generated,
}

/// <summary>
/// The category of a file by its extension. An extension is compared without regard to case, and a name whose only dot is its first character
/// (such as <c>.gitignore</c>) has no extension.
/// </summary>
public static class FileCategories
{
    // The extensions of each category, without their dots, separated by spaces. A category may be written in several lines.
    private static readonly (FileCategory Category, string Extensions)[] Lists =
    [
        (FileCategory.Script, "sh bash zsh fish ps1 psm1 psd1 bat cmd vbs applescript awk exe com msi msix appx appimage"),
        (
            FileCategory.Code,
            "cs csx vb fs fsx fsi c h cpp cc cxx hpp hxx m mm java kt kts scala sc groovy go rs py pyi ipynb rb erb php pl pm lua js mjs cjs jsx ts mts cts "
            + "tsx vue svelte dart swift ex exs erl hrl hs elm clj cljs cljc jl r sql pgsql psql html htm xhtml css scss sass less hbs cshtml razor xaml axaml "
            + "tf bicep vim proto graphql asm s zig nim"),
        (
            FileCategory.Project,
            "csproj vbproj fsproj vcxproj shproj sqlproj proj pbxproj sln slnx slnf props targets filters user suo ruleset gradle cmake mk iml gemspec cabal "
            + "rproj code-workspace sublime-project sublime-workspace"),
        (FileCategory.Text, "md markdown mdown mkd adoc asciidoc asc rst txt text tex rmd org srt patch diff"),
        (
            FileCategory.Document,
            "pdf doc docx docm dot dotx xls xlsx xlsm xlsb xlt xltx ppt pptx pptm pps ppsx pot potx odt ods odp rtf epub mobi djvu chm one vsd vsdx"),
        (
            FileCategory.Data,
            "json jsonc json5 jsonl ndjson yaml yml toml xml xsd dtd xsl xslt resx plist csv tsv tab ini cfg conf config properties settings env reg "
            + "editorconfig tfvars xshd sqlite sqlite3 db mdb accdb mdf ldf parquet avro"),
        (
            FileCategory.Media,
            "png jpg jpeg gif bmp ico cur tif tiff webp avif heic svg psd raw dng eps exr dds mp3 flac m4a wma aiff wav aac opus ogg mp4 mkv webm avi mov "
            + "wmv flv mpg mpeg m4v ogv vob ttf otf ttc woff woff2 eot"),
        (
            FileCategory.Archive,
            "zip 7z rar tar gz tgz bz2 tbz tbz2 xz txz zst tzst br lz4 jar war nupkg snupkg vsix whl deb rpm apk iso img vhd vhdx vmdk cab"),
        (
            FileCategory.Generated,
            "dll so dylib lib a o obj pdb class pyc pyo wasm map log lock tmp temp bak cache tsbuildinfo"),
    ];

    // Each extension, with its dot, in its category. The extensions are unique, so the dictionary has one category for each.
    private static readonly FrozenDictionary<string, FileCategory> ByExtension = Lists
        .SelectMany(list => list.Extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(extension => (Extension: "." + extension, list.Category)))
        .ToFrozenDictionary(item => item.Extension, item => item.Category, StringComparer.OrdinalIgnoreCase);

    /// <summary>The category of an extension, with its dot, compared without regard to case. <see cref="FileCategory.Other"/> when no category lists it.</summary>
    /// <param name="extension">The extension with its dot, such as <c>.cs</c>, or empty.</param>
    public static FileCategory Of(string extension) => ByExtension.GetValueOrDefault(extension, FileCategory.Other);

    /// <summary>
    /// The extension of a name, with its dot, as <see cref="Path.GetExtension(string)"/> gives it, except that a name which is only an extension (such
    /// as <c>.gitignore</c>) has none. Empty when there is none.
    /// </summary>
    /// <param name="name">The name of a file, without its folder.</param>
    public static string ExtensionOf(string name)
    {
        string extension = Path.GetExtension(name);
        return extension.Length == name.Length ? string.Empty : extension;
    }
}
