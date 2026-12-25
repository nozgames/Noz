@echo off
rem How long each call of the art tool takes: tests\ArtTool.Speed\Program.cs says what may stand behind it.
dotnet run --project "%~dp0tests\ArtTool.Speed\ArtTool.Speed.csproj" -c Release -v q -- %*
exit /b %errorlevel%
