#!/bin/bash
# temporary: run logic-check on the sandbox's .NET 10 SDK, restoring the net8.0 target afterwards
cd /home/claude/w/PCDynamicIsland/tools/logic-check
export DOTNET_ROOT=/home/claude/mamba/envs/dn/lib/dotnet PATH=/home/claude/mamba/envs/dn/lib/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_ROLL_FORWARD=Major
sed -i 's#<TargetFramework>net8.0</TargetFramework>#<TargetFramework>net10.0</TargetFramework>#' logic-check.csproj
rm -rf obj bin
timeout 900 dotnet run "$@" 2>&1 | grep -v "warning CS8\|warning CS0" | tail -${LC_TAIL:-60}
sed -i 's#<TargetFramework>net10.0</TargetFramework>#<TargetFramework>net8.0</TargetFramework>#' logic-check.csproj
rm -rf obj bin
