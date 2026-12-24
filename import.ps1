$editorProject = Join-Path $PSScriptRoot "src/Hosts/NoZ.Editor.Desktop/NoZ.Editor.Desktop.csproj"
dotnet run --project $editorProject -- import --project . @args
