using System.Collections.Generic;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        MotionTrack PickSceneTrack(Vector2 point, out Actor pickedOwner, out Vector3? hitPosition, bool includeRig = true)
            => PickSceneTrack(point, out pickedOwner, out hitPosition, out _, includeRig);

        MotionTrack PickSceneTrack(Vector2 point, out Actor pickedOwner, out Vector3? hitPosition,
            out (Renderer renderer, int index) surface, bool includeRig = true)
        {
            surface = default;
            (Renderer renderer, int index) nearestSurface = default;
            pickedOwner = null;
            hitPosition = null;
            if (previewCamera == null || !TraceSceneArea(viewport.contentRect).Contains(point)) return null;
            if (includeRig && modelMode && (!ribbonProfile || showMarkers))
            {
                var bone = PickBone(point);
                if (bone != null) { pickedOwner = actor; hitPosition = bone.Joint.position; return bone.Track; }
            }
            if (includeRig && modelMode && ribbonProfile && showHandles && !playing)
                foreach (var tip in PosePoints())
                    if (ProjectJoint(tip.Joint, out var projected) && (projected - point).sqrMagnitude <= 13 * 13)
                    {
                        pickedOwner = actor;
                        hitPosition = tip.Joint.position;
                        var ik = actor.ikChains.Find(c => c.Tip == tip.Joint && actor.modelSwitch.Current.Enabled(c.Handle.Track.Name));
                        return (ik?.Handle ?? tip).Track;
                    }

            var ray = SceneRay(point);
            float nearest = float.PositiveInfinity;
            Mesh baked = null;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            MotionTrack hit = null;
            Actor owner = null;
            void Check(Renderer renderer, MotionTrack track, Actor model)
            {
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff || !renderer.gameObject.activeInHierarchy ||
                    !renderer.bounds.IntersectRay(ray, out float entry) || entry > nearest) return;
                Mesh mesh;
                if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                {
                    if (baked == null) baked = new Mesh();
                    skin.BakeMesh(baked, false);
                    mesh = baked;
                }
                else if (renderer.TryGetComponent<TextMesh>(out var text))
                {
                    var local = text.transform.InverseTransformPoint(ray.origin);
                    var localRay = text.transform.InverseTransformVector(ray.direction);
                    if (Mathf.Abs(localRay.z) < 1e-6f) return;
                    float distance = -local.z / localRay.z;
                    var pointOnText = local + localRay * distance;
                    var bounds = renderer.localBounds;
                    pointOnText.z = bounds.center.z;
                    if (distance >= 0 && distance < nearest && bounds.Contains(pointOnText))
                    {
                        nearest = distance; hit = track; owner = model; nearestSurface = default;
                    }
                    return;
                }
                else mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || !mesh.isReadable) return;
                var matrix = renderer.transform.worldToLocalMatrix;
                var origin = matrix.MultiplyPoint3x4(ray.origin);
                var direction = matrix.MultiplyVector(ray.direction);
                mesh.GetVertices(vertices);
                for (int part = 0; part < mesh.subMeshCount; part++)
                {
                    if (mesh.GetTopology(part) != MeshTopology.Triangles) continue;
                    mesh.GetTriangles(indices, part);
                    for (int i = 0; i + 2 < indices.Count; i += 3)
                    {
                        if (!SceneTriangleHit(origin, direction, vertices[indices[i]], vertices[indices[i + 1]],
                            vertices[indices[i + 2]], out float distance) || distance >= nearest) continue;
                        nearest = distance; hit = track; owner = model; nearestSurface = (renderer, part);
                    }
                }
            }
            try
            {
                foreach (var prop in props)
                    if (prop.Object.layer == ForegroundLayer)
                        foreach (var renderer in prop.Renderers) Check(renderer, prop.Track, null);
                if (hit != null) { hitPosition = ray.GetPoint(nearest); surface = nearestSurface; return hit; }
                foreach (var model in drawOrder)
                    foreach (var renderer in model.shadowCasters) Check(renderer, model.modelSwitch, model);
                foreach (var prop in props)
                    if (prop.Object.layer != ForegroundLayer)
                        foreach (var renderer in prop.Renderers) Check(renderer, prop.Track, null);
            }
            finally { if (baked != null) Destroy(baked); }
            surface = nearestSurface;
            pickedOwner = owner;
            if (hit != null) hitPosition = ray.GetPoint(nearest);
            return hit;
        }

        static bool SceneTriangleHit(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0;
            var edge1 = b - a;
            var edge2 = c - a;
            var p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (determinant == 0) return false;
            var offset = origin - a;
            float u = Vector3.Dot(offset, p) / determinant;
            if (u < 0 || u > 1) return false;
            var q = Vector3.Cross(offset, edge1);
            float v = Vector3.Dot(direction, q) / determinant;
            if (v < 0 || u + v > 1) return false;
            distance = Vector3.Dot(edge2, q) / determinant;
            return distance >= 0;
        }
    }
}
