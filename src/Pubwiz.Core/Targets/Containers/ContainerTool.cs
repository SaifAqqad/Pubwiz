using Pubwiz.Core.Infrastructure.Platform;

namespace Pubwiz.Core.Targets.Containers;

/// <summary>The local container tools an image can be loaded into, named like the SDK's <c>LocalRegistry</c> values.</summary>
public enum ContainerTool
{
    Docker,
    Podman,

    /// <summary>WSL's own containers on Windows (<c>wslc</c>).</summary>
    Wslc,

    /// <summary>Apple's <c>container</c> on macOS.</summary>
    MacOSContainer
}

/// <summary>What Pubwiz knows about each <see cref="ContainerTool"/>.</summary>
public static class ContainerTools
{
    /// <summary>The first SDK that can load images into <see cref="ContainerTool.Wslc"/> and <see cref="ContainerTool.MacOSContainer"/>.</summary>
    public const int NativeToolsSdkVersion = 11;

    extension(ContainerTool tool)
    {
        /// <summary>The command, e.g. <c>docker</c>.</summary>
        public string CommandName => tool switch
        {
            ContainerTool.Docker => "docker",
            ContainerTool.Podman => "podman",
            ContainerTool.Wslc => "wslc",
            ContainerTool.MacOSContainer => "container",
            _ => throw new ArgumentOutOfRangeException(nameof(tool))
        };

        /// <summary>The name shown to the user.</summary>
        public string DisplayName => tool switch
        {
            ContainerTool.Wslc => "WSL container (wslc)",
            ContainerTool.MacOSContainer => "Apple container",
            _ => tool.ToString()
        };

        /// <summary>
        /// A tool that comes from the OS's maker. Only the SDK uses these (from <see cref="NativeToolsSdkVersion"/>), to load the
        /// images it builds; Dockerfile builds, pushes and saves go through Docker or Podman.
        /// </summary>
        public bool IsNative => tool is ContainerTool.Wslc or ContainerTool.MacOSContainer;

        /// <summary>Whether the tool exists for this machine's OS.</summary>
        public bool RunsHere => tool switch
        {
            ContainerTool.Wslc => OperatingSystemInfo.IsWindows,
            ContainerTool.MacOSContainer => OperatingSystemInfo.IsMacOS,
            _ => true
        };

        /// <summary>The arguments of a command that only succeeds when the tool's service runs; the SDK checks the same way.</summary>
        internal IReadOnlyList<string> StatusArguments => tool switch
        {
            ContainerTool.Wslc => ["image", "ls"],
            ContainerTool.MacOSContainer => ["system", "status"],
            _ => ["info"]
        };
    }
}
