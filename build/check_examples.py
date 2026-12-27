"""Run the copyable programs against the packed library in an isolated console project."""
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

from bundle import package_info
from snippets import expand


def verify(package):
    version, _ = package_info(package)
    # A Windows SDK build server can briefly keep its working directory open.
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        root = Path(tmp)
        stage = root / "guides"
        shutil.copytree("docs", stage)
        expand(stage, Path("Pgnoli.ConsumerTests").resolve())

        def blocks(page, language="csharp"):
            source = (stage / f"{page}.md").read_text(encoding="utf-8")
            return re.findall(r"^```" + language + r"\n(.*?)\n```", source, re.M | re.S)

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

        def run(name, program):
            (root / "Program.cs").write_text(program, encoding="utf-8")
            subprocess.run(["dotnet", "build", "--no-restore", "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false"],
                           check=True, cwd=root)
            output = subprocess.check_output(["dotnet", "bin/Debug/net8.0/Example.dll"], cwd=root, text=True)
            print(name, output, sep="\n")
            return output.strip()

        actual = run("quickstart", blocks("quickstart")[0])
        if actual != blocks("quickstart", "text")[0]:
            raise ValueError(f"Quickstart output drift: {actual}")
        session = run("tutorials", "\n".join(blocks("tutorials")))
        guide = (stage / "tutorials.md").read_text(encoding="utf-8")
        for trace in session.splitlines():
            if f"`{trace}`" not in guide:
                raise ValueError(f"Tutorial trace missing: {trace}")
        exchanges = re.findall(r"\{\{sequence:([^}]+)}}", guide)
        for i in range(4):
            # Strip optional startup branches, keeping the tested status message.
            names = [s.split(":")[0] for s in exchanges[i].split()
                     if not s.startswith(("SslRequest:", "CleartextPassword:", "Password:"))]
            if " ".join(names) != session.splitlines()[i]:
                raise ValueError(f"Diagram order differs from the example: {names}")
        for page in ("concepts", "types", "extensions"):
            for program in blocks(page):
                run(page, program)


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
