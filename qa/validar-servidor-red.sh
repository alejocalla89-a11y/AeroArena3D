#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."
repo_dir="$PWD"
mode="${1:-both}"
udp_port="${QA_UDP_PORT:-27115}"
health_port="${QA_HEALTH_PORT:-27116}"
output_dir="${QA_OUTPUT_DIR:-$repo_dir/entrega/evidencias/arquitectura}"
image="${QA_SERVER_IMAGE:-aeroarena3d-server:local}"
container="aeroarena-qa-server-$$"
temp_dir="$(mktemp -d)"
server_pid=""
container_started=false
mkdir -p "$output_dir"
output_dir="$(realpath "$output_dir")"

cleanup() {
    if [[ -n "$server_pid" ]]; then
        kill -TERM "$server_pid" 2>/dev/null || true
        wait "$server_pid" 2>/dev/null || true
    fi
    if [[ "$container_started" == true ]]; then
        docker rm -f "$container" >/dev/null 2>&1 || true
    fi
    rm -rf "$temp_dir"
}
trap cleanup EXIT

case "$mode" in local|docker|both) ;; *) printf 'Modo válido: local, docker o both\n'; exit 2 ;; esac

# The probe is built temporarily, keeping the distributable solution at three projects.
cat > "$temp_dir/Probe.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$repo_dir/Shared/AeroArena3D.Shared.csproj" />
  </ItemGroup>
</Project>
XML
cp qa/servidor-red/Program.cs "$temp_dir/Program.cs"
dotnet build "$temp_dir/Probe.csproj" -c Release
probe="$temp_dir/bin/Release/net8.0/Probe.dll"

wait_for_health() {
    local response
    for attempt in {1..30}; do
        if response="$(curl -fsS --max-time 1 "http://127.0.0.1:$health_port/" 2>/dev/null)"; then
            if [[ "$response" == ok ]]; then
                echo "HTTP health TCP $health_port: $response"
                return 0
            fi
        fi
        sleep .3
    done
    echo "El puerto de salud no respondió correctamente." >&2
    return 1
}

if [[ "$mode" == local || "$mode" == both ]]; then
    {
        echo "Fecha UTC: $(date -u --iso-8601=seconds)"
        echo "Comando: dotnet build Server/AeroArena3D.Server.csproj -c Release"
        dotnet build Server/AeroArena3D.Server.csproj -c Release
        echo "Comando: AEROARENA_PORT=$udp_port AEROARENA_HEALTH_PORT=$health_port AEROARENA_MIN_PLAYERS=6 AEROARENA_MAX_PLAYERS=6 dotnet Server/bin/Release/net8.0/AeroArena3D.Server.dll"
        AEROARENA_PORT="$udp_port" AEROARENA_HEALTH_PORT="$health_port" \
            AEROARENA_MIN_PLAYERS=6 AEROARENA_MAX_PLAYERS=6 \
            dotnet Server/bin/Release/net8.0/AeroArena3D.Server.dll >"$output_dir/servidor_local.log" 2>&1 &
        server_pid=$!
        wait_for_health
        echo "Comando: dotnet Probe.dll $udp_port"
        dotnet "$probe" "$udp_port"
        echo "Comando: kill -TERM $server_pid; wait $server_pid"
        kill -TERM "$server_pid"
        wait "$server_pid"
        server_pid=""
        echo "Servidor terminado correctamente. Código de salida: 0"
    } > >(tee "$output_dir/prueba_servidor_local.txt") 2>&1
fi

if [[ "$mode" == docker || "$mode" == both ]]; then
    {
        echo "Fecha UTC: $(date -u --iso-8601=seconds)"
        echo "Comando: docker build -f Server/Dockerfile -t $image ."
        docker build -f Server/Dockerfile -t "$image" .
        echo "Comando: docker run -d --name $container -p 127.0.0.1:$udp_port:27015/udp -p 127.0.0.1:$health_port:27016/tcp $image"
        docker run -d --name "$container" \
            -p "127.0.0.1:$udp_port:27015/udp" \
            -p "127.0.0.1:$health_port:27016/tcp" "$image"
        container_started=true
        wait_for_health
        echo "Comando: docker exec $container id"
        identity="$(docker exec "$container" id)"
        echo "$identity"
        [[ "$identity" != uid=0* ]]
        echo "Comando: dotnet Probe.dll $udp_port"
        dotnet "$probe" "$udp_port"
        for attempt in {1..20}; do
            health="$(docker inspect --format '{{.State.Health.Status}}' "$container")"
            [[ "$health" == healthy ]] && break
            sleep .5
        done
        echo "Docker health: $health"
        [[ "$health" == healthy ]]
        echo "Comando: docker stop $container"
        docker stop "$container"
        docker logs "$container" >"$output_dir/servidor_docker.log" 2>&1
        status="$(docker inspect --format 'running={{.State.Running}} exit={{.State.ExitCode}}' "$container")"
        echo "$status"
        [[ "$status" == 'running=false exit=0' ]]
        docker rm "$container"
        container_started=false
    } > >(tee "$output_dir/prueba_servidor_docker.txt") 2>&1
fi
