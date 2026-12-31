{
  description = "Pinned game-changes development environment";

  inputs.nixpkgs.url = "https://flakehub.com/f/NixOS/nixpkgs/0.2605";

  outputs =
    { nixpkgs, ... }:
    let
      forAllSystems = nixpkgs.lib.genAttrs [
        "aarch64-darwin"
        "x86_64-linux"
      ];
      # Building the SDK from source on macOS takes hours, so take Microsoft's binaries there.
      dotnetSdk =
        pkgs:
        if pkgs.stdenv.hostPlatform.isDarwin then
          pkgs.dotnetCorePackages."sdk_10_0-bin"
        else
          pkgs.dotnetCorePackages.sdk_10_0;
    in
    {
      devShells = forAllSystems (
        system:
        let
          pkgs = nixpkgs.legacyPackages.${system};
        in
        {
          default = pkgs.mkShell {
            packages = [
              (dotnetSdk pkgs)
              pkgs.actionlint
              pkgs.commitlint
              pkgs.dprint
              pkgs.git
              pkgs.lefthook
              pkgs.typos
            ];
            shellHook = ''
              export GAME_CHANGES_DEV_SHELL=1
              export DOTNET_CLI_TELEMETRY_OPTOUT=1
              export DOTNET_NOLOGO=1
            '';
          };
        }
      );
    };
}
