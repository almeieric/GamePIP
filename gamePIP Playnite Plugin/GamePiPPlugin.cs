using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace GamePiPPlaynitePlugin
{
    public class GamePiPPlugin : GenericPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public override Guid Id { get; } = Guid.Parse("7e4c9a21-5b8d-4f3a-9c61-2d8e4a1b7f90");

        private Process _gamePipProcess;
        private readonly string _configPath;

        public GamePiPPlugin(IPlayniteAPI api) : base(api)
        {
            _configPath = Path.Combine(GetPluginUserDataPath(), "gamepip_path.txt");
        }

        private string GetGamePiPExePath()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    string saved = File.ReadAllText(_configPath).Trim();
                    if (File.Exists(saved)) return saved;
                }
            }
            catch { }

            string defaultPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                "GamePiP", "GamePiP.exe");
            return File.Exists(defaultPath) ? defaultPath : null;
        }

        private void AskAndSaveExePath()
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "Selecione o executável GamePiP.exe",
                Filter = "GamePiP.exe|GamePiP.exe|Executáveis (*.exe)|*.exe"
            })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    Directory.CreateDirectory(GetPluginUserDataPath());
                    File.WriteAllText(_configPath, ofd.FileName);
                    PlayniteApi.Dialogs.ShowMessage($"Caminho salvo:\n{ofd.FileName}", "GamePiP");
                }
            }
        }

        private void LaunchGamePiP(Game game)
        {
            string exe = GetGamePiPExePath();
            if (string.IsNullOrEmpty(exe))
            {
                AskAndSaveExePath();
                exe = GetGamePiPExePath();
                if (string.IsNullOrEmpty(exe)) return;
            }

            try
            {
                // Garante que não abra mais de um processo simultâneo do GamePiP
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                {
                    try { p.CloseMainWindow(); p.WaitForExit(1000); } catch { }
                }
                KillGamePiP();
                string gameName = (game?.Name ?? "").Replace("\"", "");
                string args = $"--game \"{gameName}\" --cover \"Edge\"";

                _gamePipProcess = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Erro ao iniciar GamePiP.");
                PlayniteApi.Dialogs.ShowErrorMessage($"Erro ao abrir o GamePiP:\n{ex.Message}", "GamePiP");
            }
        }

        private void KillGamePiP()
        {
            try
            {
                if (_gamePipProcess != null && !_gamePipProcess.HasExited)
                {
                    _gamePipProcess.CloseMainWindow();
                    _gamePipProcess = null;
                }
            }
            catch { }
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            if (args.Games == null || args.Games.Count != 1) yield break;
            var game = args.Games[0];

            yield return new GameMenuItem
            {
                Description = "Abrir jogo no GamePiP",
                MenuSection = "GamePiP",
                Action = _ =>
                {
                    LaunchGamePiP(game);
                    PlayniteApi.StartGame(game.Id);
                }
            };

            yield return new GameMenuItem
            {
                Description = "Configurar caminho do GamePiP.exe...",
                MenuSection = "GamePiP",
                Action = _ => AskAndSaveExePath()
            };
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            base.OnGameStopped(args);
            KillGamePiP();
        }
    }
}
