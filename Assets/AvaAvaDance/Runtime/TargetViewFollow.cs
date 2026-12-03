using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        Actor viewFollowActor;
        Transform viewFollowTarget;
        Vector3 viewFollowOrigin;

        void FollowViewTarget(bool bone, bool output = false)
        {
            if (actor.avatar == null) return;
            Transform target = bone ? actor.selectedBone?.Joint : actor.logicalPelvis?.Joint ?? actor.avatar.transform;
            if (target == null) return;
            viewOptions.followActor = output ? actor.id : null;
            viewOptions.followBone = output && bone ? actor.selectedBone.Track.Id : null;
            viewOptions.followOrigin = output ? target.position : Vector3.zero;
            viewFollowActor = actor; viewFollowTarget = target; viewFollowOrigin = target.position;
            ApplyView();
        }

        void StopViewTargetFollow()
        {
            viewOptions.followActor = null; viewOptions.followBone = null; viewOptions.followOrigin = Vector3.zero;
            viewFollowActor = null; viewFollowTarget = null; ApplyView();
        }

        Vector3 ViewTargetFollowOffset()
        {
            if ((exporting && string.IsNullOrEmpty(viewOptions.followActor)) || viewFollowTarget == null || viewFollowActor == null ||
                viewFollowActor.avatar == null || !drawOrder.Contains(viewFollowActor)) return Vector3.zero;
            return viewFollowTarget.position - viewFollowOrigin;
        }

        void RestoreTargetFollow()
        {
            viewFollowActor = drawOrder.Find(a => a.id == viewOptions.followActor && !string.IsNullOrEmpty(a.id));
            viewFollowTarget = viewFollowActor == null ? null : string.IsNullOrEmpty(viewOptions.followBone)
                ? viewFollowActor.logicalPelvis?.Joint ?? viewFollowActor.avatar.transform
                : viewFollowActor.bones.Find(b => b.Track.Id == viewOptions.followBone)?.Joint;
            viewFollowOrigin = viewOptions.followOrigin;
            if (viewFollowTarget == null) StopViewTargetFollow();
        }

        void UpdateTargetViewFollow()
        {
            if (viewFollowActor == null) return;
            if (viewFollowTarget == null || viewFollowActor.avatar == null || !drawOrder.Contains(viewFollowActor))
            { StopViewTargetFollow(); return; }
            ApplyView();
        }

        void ShowViewTargetFollow()
        {
            ShowDialog("視点の連続追従", out var body);
            body.Add(new Label("現在の構図を保ち、選んだ対象の移動分だけ視点を動かします。撮影追従を選ぶと、作品に保存し、動画・静止画にも反映します。"));
            Action(body, "現在モデルを追従", true, () => { FollowViewTarget(false); CloseDialog(); }).SetEnabled(actor.avatar != null);
            Action(body, "選択ボーンを追従", true, () => { FollowViewTarget(true); CloseDialog(); }).SetEnabled(actor.avatar != null && actor.selectedBone != null);
            Action(body, "撮影追従（モデル）", true, () => { FollowViewTarget(false, true); CloseDialog(); }).SetEnabled(actor.avatar != null);
            Action(body, "撮影追従（選択ボーン）", true, () => { FollowViewTarget(true, true); CloseDialog(); }).SetEnabled(actor.selectedBone != null);
            Action(body, "追従解除", true, () => { StopViewTargetFollow(); CloseDialog(); });
            Action(body, "閉じる", true, CloseDialog);
        }
    }
}
