# Functions for a script on the Mac (W is the work folder, T the worktree's folder in it): work_env <temp folder>, the environment in which everything a build, a test or a game
# writes stays under the work folder.
work_env() {
    mkdir -p "$T/home/Library/Application Support" "$1"
    # CFFIXED_USER_HOME: the home macOS itself answers with (.NET's LocalApplicationData is asked from
    # it, not from HOME), so nothing lands in the user's own ~/Library.
    export HOME="$T/home" CFFIXED_USER_HOME="$T/home" DOTNET_CLI_HOME="$T/home" TMPDIR="$1/"
    # (~/.local/bin, read only: uv, which makes a tool's Python; what it fetches stays in $W.)
    export DOTNET_ROOT="$W/dotnet" PATH="$W/dotnet:$PATH:$(dirname "$W")/.local/bin" NUGET_PACKAGES="$W/nuget"
    export UV_CACHE_DIR="$W/uv/cache" UV_PYTHON_INSTALL_DIR="$W/uv/python"
    export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
           DOTNET_GENERATE_ASPNET_CERTIFICATE=false MSBUILDDISABLENODEREUSE=1
}
