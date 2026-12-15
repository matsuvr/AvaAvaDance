using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Import;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        Button shaderAddButton;
        bool shaderInstalling;
        CancellationTokenSource shaderDownloadCancellation;
        const string ShaderButtonHint = "シェーダー、追加マテリアル・テクスチャを読み込み";
        WorkspaceNode dependencyNotice;
        Label dependencyMessage;
        Actor noticeOwner;

        static IEnumerable<PackageDependency> Dependencies(Actor target)
        {
            foreach (var request in target.missingShaders)
                yield return request.Dependency ?? new PackageDependency { Kind=DependencyKind.Shader, Name=request.ExactName,
                    Guid=request.Guid, UsedBy=request.Material?.name };
            foreach (var request in target.missingAssets) yield return request;
        }

        void SetupDependencyNotice(WorkspaceNode bar)
        {
            dependencyNotice = new WorkspaceNode { name="dependency-notice" };
            dependencyNotice.AddToClassList("row");
            bar.parent.Insert(bar.parent.IndexOf(bar)+1,dependencyNotice);
            dependencyMessage = new Label();
            dependencyNotice.Add(dependencyMessage);
            Action(dependencyNotice,"不足の詳細",true,ShowMissingShaderMaterials);
            Action(dependencyNotice,"閉じる",true,()=>ShowImportDependencies(null));
            dependencyNotice.style.display=DisplayStyle.None;
        }

        void ShowImportDependencies(Actor target)
        {
            noticeOwner=target;
            RefreshMissingShaderButton();
        }
        void RefreshMissingShaderButton()
        {
            if(shaderAddButton==null)return;
            var missing=drawOrder.SelectMany(Dependencies).GroupBy(d=>(d.Kind, identity:d.Guid??d.Name??d.UsedBy)).Select(g=>g.First()).ToArray();
            string Summary(IEnumerable<PackageDependency> items) => string.Join("・",items.GroupBy(d=>d.KindLabel)
                .Select(g=>g.Key+" "+g.Count()+"件"));
            shaderAddButton.EnableInClassList("missing-shaders",missing.Length>0);
            shaderAddButton.text=missing.Length==0 ? "シェーダー追加" : "素材追加（"+Summary(missing)+"不足）";
            shaderAddButton.tooltip=missing.Length==0 ? ShaderButtonHint : string.Join("\n",missing.Take(12).Select(d=>d.KindLabel+"　"+(d.Name??d.UsedBy??d.Guid)));
            if (noticeOwner!=null && (!drawOrder.Contains(noticeOwner) || !Dependencies(noticeOwner).Any())) noticeOwner=null;
            dependencyNotice.style.display=noticeOwner==null ? DisplayStyle.None : DisplayStyle.Flex;
            if (noticeOwner!=null)
            {
                var needed=Dependencies(noticeOwner).GroupBy(d=>(d.Kind, identity:d.Guid??d.Name??d.UsedBy)).Select(g=>g.First());
                dependencyMessage.text=noticeOwner.label+" に "+Summary(needed)+" が不足しています。「不足の詳細」で使用箇所と追加方法を確認できます。";
            }
        }

        static string ShaderInstallResult(string message,int applied) =>
            applied==0 ? message : message+" シーンの材質 "+applied+" 件に適用しました。";

        bool OfficialShaderLoaded(OfficialShaderRelease release) => release == OfficialShaderCatalog.Vrm &&
            shaderLibrary.Resolve(null, "VRM/MToon") != null && shaderLibrary.Resolve(null, "VRM10/MToon10") != null;

        void OpenShaderMenu()
        {
            if (shaderInstalling || importing || exporting || modal != null || importDialog != null) return;
            CloseMenu();
            var menu = new CommandMenuBuilder();
            if (drawOrder.Any(model => Dependencies(model).Any()))
            {
                menu.AddItem("不足しているシェーダー・素材を確認…", false, ShowMissingShaderMaterials);
                menu.AddSeparator("");
            }
            foreach (var release in OfficialShaderCatalog.All)
                menu.AddItem(release.Title + (OfficialShaderLoaded(release) ? "（導入済み・ライセンス）" : " を導入…"),
                    OfficialShaderLoaded(release), () => ShowShaderLicense(release));
            menu.AddItem("lilToon の版を指定して導入…", false, SelectLilToonVersion);
            menu.AddSeparator("");
            menu.AddItem("シェーダー・素材のパッケージを追加…", false, PickShaderPackage);
            menu.DropDown(shaderAddButton.worldBound, shaderAddButton, false);
        }

        void ShowMissingShaderMaterials()
        {
            ShowDialog("不足しているシェーダー・素材",out var body);
            body.GetFirstAncestorOfType<ScrollView>().AddToClassList("shader-license-dialog");
            var groups=drawOrder.SelectMany(model=>Dependencies(model).Select(d=>(model:model.label,dep:d)))
                .GroupBy(row=>(row.dep.Kind,identity:row.dep.Guid??row.dep.Name??row.dep.UsedBy)).ToArray();
            Label Line(string text)
            {
                var label=new Label(text);
                label.AddToClassList("shader-license-description"); body.Add(label);
                return label;
            }
            Line(string.Join("、",groups.SelectMany(g=>g.Select(r=>r.model)).Distinct())).name="missing-shader-materials";
            Line("アバターの配布ページ・READMEで必要なパッケージを確認し、取得した .unitypackage または .avadshader を「取得済みのパッケージを追加…」から選んでください。");
            var actions=Box(body,"dependency-actions","row");
            Action(actions,"取得済みのパッケージを追加…",true,()=>{CloseDialog();PickShaderPackage();});
            Action(actions,"閉じる",true,CloseDialog);
            foreach (var group in groups)
            {
                var dep=group.First().dep;
                var heading=Line(dep.KindLabel+"　"+(dep.Name??dep.UsedBy??dep.Guid));
                heading.AddToClassList("dependency-title");
                Line("使用箇所　"+string.Join("、",group.Select(row=>row.model+" / "+row.dep.UsedBy).Distinct()));
                if (dep.Guid!=null) Line("GUID　"+dep.Guid);
                foreach (var failure in group.Select(row=>row.dep.TextureFailure).Where(text=>text!=null).Distinct())
                    Line(failure);
                if (dep.TextureFailure!=null) continue;
                if (dep.Included) Line("参照先はアバターに同梱されています。対応するシェーダーパック、または ShaderLab ソースを含む元の .unitypackage を追加してください。");
                else if (dep.Kind!=DependencyKind.Shader || PackageDependency.External(dep.Guid) || dep.Name!=null)
                    Line(dep.Name==null ? "参照に名前が記録されていません。配布元の案内か GUID で特定できます。" :
                        "配布元でこの"+dep.KindLabel+"を含むパッケージを確認してください。");
                else { Line("Unity 内蔵シェーダーの参照をこの Player で解決できません。"); continue; }
                if (dep.OfficialPack == OfficialShaderCatalog.Vrm.Id)
                {
                    var release = OfficialShaderCatalog.Vrm;
                    Action(body,release.Title+" を導入…",true,()=>ShowShaderLicense(release));
                }
                string url=dep.SearchUrl;
                var link=Action(body,dep.Name==null ? "GUID で Google 検索" : "「"+dep.Name+"」を Google 検索",true,()=>Application.OpenURL(url));
                link.tooltip=url;
                var address=new TextField {value=url,isReadOnly=true,tooltip="URL"};
                address.AddToClassList("dependency-url");body.Add(address);
            }
        }

        void SelectLilToonVersion()
        {
            shaderLibrary.EnsureRestored();
            ShowDialog("lilToon の版を指定して導入", out var body);
            body.Add(new Label("現在の版　" + (installedLilToonVersion ?? "未導入")));
            body.Add(new Label("公式 VPM で確認するバージョンを入力してください。例　1.8.3"));
            var input = new TextField { name = "liltoon-version", tooltip = "lilToon の版を指定して導入" };
            body.Add(input);
            var row = Box(body, "liltoon-actions", "row");
            Action(row, "キャンセル", true, CloseDialog);
            var install = Action(row, "指定版を導入", false, () =>
            {
                string version = input.value.Trim();
                CloseDialog();
                PickShaderPackageVersion(version);
            });
            input.RegisterValueChangedCallback(e => install.SetEnabled(
                System.Text.RegularExpressions.Regex.IsMatch(e.newValue.Trim(), @"\A[0-9]+\.[0-9]+\.[0-9]+\z")));
            input.Focus();
        }

        void PickShaderPackage() => PickShaderPackageVersion(null);

        async void PickShaderPackageVersion(string version)
        {
            if (shaderInstalling || importing || exporting) return;
            try
            {
                string path = null;
                if (version == null)
                {
                    path = PackageFileDialog.Open("シェーダー・素材のパッケージを選択", "unitypackage;avadshader;shader");
                    if (string.IsNullOrEmpty(path)) return;
                }
                shaderInstalling = true; shaderAddButton.SetEnabled(false);
                status.text = "シェーダーを読み込み中…";
                using var operation = BeginProjectOperation();
                if (version == null) status.text = await LoadShaderFile(path);
                else
                {
                    var request = new Newtonsoft.Json.Linq.JObject
                    {
                        ["vpmRepositories"] = new Newtonsoft.Json.Linq.JArray(VpmInstaller.OfficialRepository),
                        ["vpmDependencies"] = new Newtonsoft.Json.Linq.JObject { [VpmInstaller.LilToon] = version }
                    };
                    status.text = await InstallVpm(new UnityPackageReader.PackageAsset(null, VpmInstaller.ConfigPath,
                        System.Text.Encoding.UTF8.GetBytes(request.ToString()), null));
                }
            }
            catch (Exception ex) { if (this != null) status.text = "シェーダー追加中止: " + ex.Message; }
            finally { shaderInstalling = false; shaderAddButton?.SetEnabled(true); }
        }

        void ShowShaderLicense(OfficialShaderRelease release)
        {
            ShowDialog(release.Title + " " + release.Version + " のライセンス", out var body);
            body.GetFirstAncestorOfType<ScrollView>().AddToClassList("shader-license-dialog");
            var description = new Label(release.Title + " " + release.Version + " を " +
                "UniVRM の GitHub リリース" +
                " からダウンロードします。導入後は読み込み済みの対応する材質にも適用します。\nライセンス本文と第三者の権利表示を確認してください。");
            description.AddToClassList("shader-license-description"); body.Add(description);
            var links = Box(body, "shader-links", "row");
            Action(links, "公式配布ページ", true, () => Application.OpenURL(release.Page));
            var license = Resources.Load<TextAsset>("ShaderLicenses/" + release.Id);
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("shader-license-text"); body.Add(scroll);
            var text = new Label(license?.text ?? "ライセンス文書が見つかりません。アプリ一式を再配置してください。");
            text.style.whiteSpace = WhiteSpace.Normal; scroll.Add(text);
            var agreement = new Toggle { text = "上記のライセンスと第三者の権利表示を確認し、同意します", name = "shader-license-consent" };
            body.Add(agreement);
            var actions = Box(body, "shader-license-actions", "row");
            bool loaded = OfficialShaderLoaded(release);
            var install = new Button(() => InstallOfficialShader(release)) { name = "shader-install", text = loaded ? "導入済み" : "同意してダウンロード・適用" };
            install.SetEnabled(false); actions.Add(install);
            agreement.RegisterValueChangedCallback(e => install.SetEnabled(e.newValue && license != null && !loaded && !shaderInstalling));
            Action(actions, "閉じる", true, CloseDialog);
        }

        async void InstallOfficialShader(OfficialShaderRelease release)
        {
            if (shaderInstalling) return;
            shaderInstalling = true; shaderAddButton.SetEnabled(false);
            shaderDownloadCancellation = new CancellationTokenSource();
            var cancellation = shaderDownloadCancellation;
            ShowDialog(release.Title + " を導入中", out var body);
            var progressLabel = new Label("公式配布物を確認中…"); body.Add(progressLabel);
            var cancel = Action(body, "キャンセル", true, () => cancellation.Cancel());
            var progress = new Progress<string>(message => {
                if (this == null || cancellation.IsCancellationRequested) return;
                progressLabel.text = message; status.text = message;
            });
            try
            {
                var pack = await OfficialShaderStore.PrepareVerifiedPack(release, OfficialShaderStore.PayloadDirectory, progress, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (this == null) return;
                shaderLibrary.EnsureRestored();
                shaderLibrary.LoadVerifiedPack(release, pack.bytes, pack.digest);
                int changed = ReapplyPackageShaders();
                OfficialShaderStore.WriteConsent(release, pack.digest);
                status.text = ShaderInstallResult(release.Title + " " + release.Version + " を導入しました。", changed);
                Debug.Log("AVA_OFFICIAL_SHADER_INSTALLED " + release.Id + " " + release.Version + " materials=" + changed);
            }
            catch (OperationCanceledException) { if (this != null) status.text = "シェーダーの導入をキャンセルしました。"; }
            catch (Exception ex) { if (this != null) status.text = "シェーダー導入失敗: " + ex.Message; Debug.LogWarning(ex); }
            finally
            {
                shaderInstalling = false;
                shaderDownloadCancellation = null;
                cancellation.Dispose();
                if (this != null) { shaderAddButton.SetEnabled(true); CloseDialog(); }
            }
        }

        int ReapplyPackageShaders()
        {
            boundLookRevision = materialInspectorRevision = -1;
            foreach (var item in sceneMaterials.Values.ToArray())
                if (!string.IsNullOrEmpty(item.data.shaderGuid) && ImportedShader(item.data.shaderGuid) != item.material.shader)
                    SetSceneMaterial(item.data.id, item.data);
            int changed = 0;
            var previous = actor;
            try
            {
                foreach (var target in drawOrder)
                {
                    var ready = target.missingShaders.Select(request => (request,shader:request.Resolve(shaderLibrary)))
                        .Where(pair => pair.shader != null).ToArray();
                    if (ready.Length==0) continue;
                    RestoreSurfaces(previewCamera);
                    actor = target;
                    RestoreModelDisplay();
                    try
                    {
                        foreach (var pair in ready)
                        {
                            pair.request.Apply(pair.shader,target.importedResources);
                            target.missingShaders.Remove(pair.request);
                            changed++;
                        }
                    }
                    finally { ApplyModelDisplay(); }
                }
            }
            finally
            {
                actor = previous;
                if(changed>0){BindShadowRenderers();sourceRevision++;}
                RefreshMissingShaderButton();
            }
            return changed;
        }
    }
}
