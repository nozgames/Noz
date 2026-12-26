//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  ImportProgram <project> [<text>]: imports it and says what the importer says. At the first message
//  with that text it says AT and stands still until it is sent a line.
//

using NoZ;
using NoZ.Editor;
using NoZ.Editor.Graphics3D;

var stopAt = args.Length > 1 ? args[1] : null;
Log.Listener = (_, message) =>
{
    lock (args)
    {
        Console.WriteLine(message);
        if (stopAt == null || !message.Contains(stopAt, StringComparison.Ordinal)) return;
        stopAt = null;
        Console.WriteLine("AT");
        Console.ReadLine();
    }
};
try
{
    var config = new EditorConfig(PropertySet.LoadFile(Path.Combine(args[0], "editor.cfg"))!);
    return ProjectImport.Run(args[0], config, Graphics3DImport.RegisterDocumentTypes, new ImportOptions()) == ProjectImport.Outcome.ImportedWithFailures ? 1 : 0;
}
catch (ImportException e)
{
    Console.WriteLine("error: " + e.Message);
    return 1;
}
