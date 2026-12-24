# source this before using dotnet in this repo (Homebrew's dotnet@10 is not on PATH)
if [ -d /opt/homebrew/opt/dotnet@10 ]; then
  export DOTNET_ROOT=/opt/homebrew/opt/dotnet@10/libexec
  export PATH=/opt/homebrew/opt/dotnet@10/bin:$PATH
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
