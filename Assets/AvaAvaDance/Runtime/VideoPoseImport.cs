using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void ChooseVideoPose()
        {
            if (actor.humanBones == null || actor.humanBones.Count == 0) {
                status.text = "Humanoidモデルを選んでください。"; return;
            }
            ShowDialog("人物動画からモーションを生成", out var body);
            body.Add(new Label("全身が映る1人の動画を選んでください。端末内で姿勢を推定し、現在フレームからボーンキーを登録します。Windows版uvが必要です。初回は解析ライブラリを取得します。"));
            Action(body, "動画を選んで解析", true, () => FileAction("人物動画", BackdropVideoFilter, false, path => RunProjectAction(EstimateVideoPose(path))));
            Action(body, "キャンセル", true, CloseDialog);
        }

        static async Task<string> RunPoseTool(string tool, string arguments, string directory, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(tool, arguments) {
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.EnvironmentVariables.Remove("__PYVENV_LAUNCHER__");
            start.EnvironmentVariables.Remove("PYTHONHOME");
            start.EnvironmentVariables.Remove("PYTHONPATH");
            start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            using var process = Process.Start(start);
            Task<string> output = process.StandardOutput.ReadToEndAsync(), errors = process.StandardError.ReadToEndAsync();
            try {
                while (!process.HasExited) await Task.Delay(100, token).ConfigureAwait(false);
                string detail = (await errors.ConfigureAwait(false)).Trim();
                string result = (await output.ConfigureAwait(false)).Trim();
                if (process.ExitCode != 0) throw new IOException(detail.Length > 900 ? detail.Substring(detail.Length-900) : detail);
                return result;
            } finally {
                if (!process.HasExited) {
                    using var stop = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                        "/PID " + process.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true });
                    await Task.Run(() => stop.WaitForExit()).ConfigureAwait(false);
                    await Task.WhenAll(output, errors).ConfigureAwait(false);
                }
            }
        }

        async Task EstimateVideoPose(string path)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            string directory = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var owner = actor; int at = frame; long generation = documentGeneration;
            try {
                using var operation = BeginProjectOperation();
                ShowDialog("人物動画を解析中", out var body);
                body.Add(new Label("解析が終わると、推定した全身の動きをモデルに適用します。"));
                Action(body, "キャンセル", true, cancellation.Cancel);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "estimate.py"), Resources.Load<TextAsset>("VideoPoseEstimator").text);
                string uv = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "uv.exe");
                if (!File.Exists(uv)) uv = "uv.exe";
                await RunPoseTool(uv, "run --isolated --no-project --python 3.11 --with mediapipe==0.10.21 --with numpy==1.26.4 --with opencv-contrib-python==4.11.0.86 python -I estimate.py \"" +
                    Path.GetFullPath(path) + "\" motion.bvh", directory, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (actor != owner || frame != at || documentGeneration != generation || !modelMode)
                    throw new InvalidOperationException("編集中のモデルまたはフレームが変わりました。");
                LoadHumanoidMotion(Path.Combine(directory, "motion.bvh"));
                status.text = "人物動画から生成　" + status.text;
            } catch (OperationCanceledException) { if (this != null) status.text = "人物動画の解析をキャンセルしました。"; }
            catch (Exception ex) { if (this != null) ReportActionError("人物動画の解析中止　",ex); }
            finally {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
                if (this != null) CloseDialog();
            }
        }
    }
}
