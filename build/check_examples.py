"""Run the copyable programs against the packed library in an isolated console project."""
from pathlib import Path
import shutil
import socket
import struct
import subprocess
import sys
import tempfile

from bundle import package_info
from snippets import answer_programs, blocks, expand


def exchange(port, extended, table):
    """Send independent frontend frames and check the replies from the published example."""
    def frame(tag, payload=b""):
        return tag + struct.pack("!I", len(payload) + 4) + payload

    with socket.create_connection(("127.0.0.1", port), timeout=10) as client, client.makefile("rb") as stream:
        def check(request, tags):
            client.sendall(request)
            rows = []
            for tag in tags:
                actual = stream.read(1)
                if actual != tag.encode():
                    raise ValueError(f"Expected {tag}, got {actual!r}")
                size, = struct.unpack("!I", stream.read(4))
                payload = stream.read(size - 4)
                if tag == "D":
                    rows.append(payload)
                if tag == "Z" and payload != b"I":
                    raise ValueError("Expected idle")
            return rows

        check(frame(b"", b"\0\3\0\0user\0demo\0database\0answer\0\0"), "RSZ")
        check(frame(b"Q", b"SELECT 7;\0"), "EZ")
        if extended:
            def parameter(value):
                return (frame(b"P", b"\0SELECT $1\0\0\0")
                        + frame(b"B", b"\0\0\0\0\0\1" + struct.pack("!I", len(value)) + value + b"\0\0")
                        + frame(b"D", b"P\0") + frame(b"E", bytes(5)))

            check(parameter(b"apple") + frame(b"Q", b"ignored\0") + frame(b"S"), "12TEZ")
            if check(parameter(b"7") + frame(b"S"), "12TDCZ") != [bytes.fromhex("00010000000137")]:
                raise ValueError("Wrong bound result")
        if table:
            rows = check(frame(b"Q", b"SELECT * FROM answers;\0"), "TDDDCZ")
            expected = ["000200000002343200000006616E73776572",
                        "0002000000023433FFFFFFFF", "000200000002343400000000"]
            if rows != list(map(bytes.fromhex, expected)):
                raise ValueError(f"Wrong table rows: {rows}")
        if check(frame(b"Q", b"SELECT 42;\0"), "TDCZ") != [bytes.fromhex("0001000000023432")]:
            raise ValueError("Wrong static answer")
        client.sendall(frame(b"X"))


def verify(package, backend=False):
    version, _ = package_info(package)
    # A Windows SDK build server can briefly keep its working directory open.
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        root = Path(tmp)
        stage = root / "guides"
        shutil.copytree("docs", stage)
        expand(stage, Path("Pgnoli.ConsumerTests").resolve())

        project = root / "Example.csproj"
        project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="Pgnoli" Version="[{version}]" /></ItemGroup>
</Project>""", encoding="utf-8")
        subprocess.run(["dotnet", "restore", "--disable-build-servers", "--source", str(package.resolve().parent),
                        "--packages", str(root / "packages"), "-p:NuGetAudit=false"], cwd=root, check=True)

        def compile_program(program):
            (root / "Program.cs").write_text(program, encoding="utf-8")
            subprocess.run(["dotnet", "build", "--no-restore", "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false"],
                           check=True, cwd=root)

        command = ["dotnet", "bin/Debug/net8.0/Example.dll"]

        def server(program, extended=False, table=False, inspect_backend=False):
            compile_program(program.replace("IPAddress.Loopback, 55432", "IPAddress.Loopback, 0"))
            with subprocess.Popen(command, cwd=root, stdout=subprocess.PIPE, text=True) as process:
                try:
                    port = int(process.stdout.readline().strip().split(":")[-1])
                    exchange(port, extended, table)
                    output, _ = process.communicate(timeout=10)
                    if process.returncode or (extended and "demo requested answer" not in output):
                        raise ValueError(f"Unexpected server output: {output}")
                    if inspect_backend and "42" not in output.splitlines():
                        raise ValueError("Missing backend result")
                finally:
                    if process.poll() is None:
                        process.kill()

        programs = answer_programs(stage)
        server(programs["static"])
        server(programs["parameter"], extended=True)
        server(programs["machine"], extended=True, table=True)
        program = programs["table"]
        inspect, receive = blocks(stage, "concepts")
        if backend:
            program = program.replace("Send(Ok.Create());", "Inspect();\nSend(Ok.Create());") + "\n" + inspect
        server(program, extended=True, table=True, inspect_backend=backend)
        for example in [receive, *blocks(stage, "types"), *blocks(stage, "characters"),
                        *blocks(stage, "temporal"), *blocks(stage, "extensions")]:
            compile_program(example)
            subprocess.run(command, cwd=root, check=True, timeout=15)


if __name__ == "__main__":
    verify(Path(sys.argv[1]), backend="--backend" in sys.argv[2:])
