namespace GedayExporter.Cli;

internal static class Help
{
    public static void Print()
    {
        Console.WriteLine("""
            geday-exporter, unofficial asset exporter for the Gears of War: E-Day beta

            Usage: geday-exporter --game <Paks folder> [--out <folder>] [options] [categories]

            Input / output:
              -g, --game <path>       Folder with the pakchunk*-Windows.utoc containers (required)
              -o, --out <path>        Output folder (default: ./export). export.log is written here.
              --mappings <path>       Mappings .usmap or .jmap (default: auto-detect; see GEDAY_MAPPINGS)
              -m, --mod <path>        Extra folder of .pak/.utoc/.ucas to mount on top (repeatable)
              -f, --filter <text>     Only paths containing this text, case-insensitive (repeatable)

            Categories (default: --maps --audio):
              --textures              Textures and materials as PNG (+ material JSON)
              --images                Image textures only as PNG, fastest, no material probe
              --meshes                Static and skeletal meshes as glTF 2.0
              --animations            Skeletal animations as .ueanim (needs CUE4Parse-Natives, see README)
              --audio                 Wwise audio as .wav via vgmstream (English unless --all-audio)
              --maps                  Level files as raw .umap
              --raw                   Every package as raw .uasset
              --text                  In-game text (localization tables) as CSV, one file per language
              --all                   All of the above
              --all-audio             Include every audio language
              --lang <culture>        Limit --text to a language, e.g. en (repeatable)

            Meshes and audio:
              --mesh-textures <mode>  embed (default): base color + normal map inside each .glb
                                      none: geometry and materials only (smallest files)
              --mesh-texture-size <px> Largest embedded texture edge (default 2048, 0 = full size)
              --nanite <mode>         only (default): full-detail Nanite mesh, regular LOD0 if none
                                      off: regular LODs only (smaller, game fallback detail)
                                      first / last: both, Nanite as the main file or as _Nanite
              --anim-format <fmt>     ueformat (default): .ueanim  |  actorx: .psa
              --no-audio-names        Skip AudioByEvent/AudioByMedia folders (named copies of the audio)

            Comparing builds:
              --snapshot <file>       Record every file's size and hash (fast; reads the .utoc tables)
              --diff <old> <new>      Compare two snapshots: what a patch added, changed, removed.
                                      No --game needed; with --out, also writes diff.csv
              --changed-since <file>  Export only files added or changed since that snapshot

            Other modes (no export):
              --validate              Check the mappings against this install; prints V|key=value
              --list-dirs             Print every asset folder as "DIR <path>"
              --list-files [text]     Print matching files as "FILE|<path>|<size>"
              --thumbs                Write small PNG previews for matches into --out (THUMB| lines)
              --thumb-size <px>       Max thumbnail size for --thumbs (default 192)
              --manifest              Write path manifests instead of exporting
              --content-manifest      Write path, size and SHA-256 of decompressed contents
              --dump-json             Dump each package's parsed properties as JSON
              --dump-meta             Dump IoStore export metadata to meta.json
              --dry-run               Count what would be exported, write nothing
              --dialog-map              Map character/bucket/role to media IDs (dialogue_map.csv)

            Environment:
              GEDAY_PARALLEL          Decode threads (default min(4, cores))
              GEDAY_VGMSTREAM         Path to vgmstream-cli if it is not next to the exporter
              GEDAY_JMAP              Path to a .jmap to prefer during auto-detection
              GEDAY_MAPPINGS          Path to a .usmap. Without it, auto-detection also takes the
                                      newest Mappings*.usmap next to the exporter or in
                                      Desktop, Downloads or Documents

            Exit codes:
              0    finished (individual assets can still fail, see export.log)
              1    fatal error, or --validate found the mappings do not match
              2    invalid command line or missing input
              130  stopped (Ctrl+C / SIGTERM)
            """);
    }
}
