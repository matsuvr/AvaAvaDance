---------------------- MODULE AccessoryBinding ----------------------
EXTENDS Naturals
VARIABLES phase, source, bone, camera, parent, local, world, pivot, saved
vars == <<phase, source, bone, camera, parent, local, world, pivot, saved>>
Angles == 0..3
CameraParents == {"camera", "plane", "foreground"}
Axis(p) == IF p = "joint" THEN bone ELSE IF p \in CameraParents THEN camera ELSE 0
Binding == <<parent, local, pivot>>
Init == /\ phase = "read" /\ source \in {"fbx","glb","empty","invalid"}
        /\ bone \in Angles /\ parent = "world" /\ local = 0 /\ world = 0
        /\ pivot = 0 /\ saved = <<>> /\ camera = 0
Import == /\ phase = "read"
          /\ phase' = IF source \in {"fbx","glb"} THEN "active" ELSE "rejected"
          /\ UNCHANGED <<source, bone, parent, local, world, pivot, saved>>
Delete == /\ phase = "active" /\ phase' = "detached"
          /\ UNCHANGED <<source, bone, parent, local, world, pivot, saved>>
UndoDelete == /\ phase = "detached" /\ phase' = "active"
              /\ UNCHANGED <<source, bone, parent, local, world, pivot, saved>>
ReleaseActor == /\ phase \in {"active", "detached"} /\ parent = "joint"
                /\ parent' = "world" /\ local' = world
                /\ UNCHANGED <<phase, source, bone, world, pivot, saved>>
Reparent == /\ phase = "active"
            /\ parent' \in {"world", "joint"} \cup CameraParents
            /\ local' = (world + 4 - Axis(parent')) % 4
            /\ UNCHANGED <<phase, source, bone, world, pivot, saved>>
Match == /\ phase = "active" /\ parent # "world"
         /\ local' = 0 /\ world' = Axis(parent)
         /\ UNCHANGED <<phase, source, bone, parent, pivot, saved>>
Turn == /\ phase = "active" /\ bone' = (bone + 1) % 4
        /\ world' = IF parent = "joint" THEN (bone' + local) % 4 ELSE world
        /\ UNCHANGED <<phase, source, parent, local, pivot, saved>>
Shoot == /\ phase = "active" /\ camera' = (camera + 1) % 4
         /\ world' = IF parent \in CameraParents THEN (camera' + local) % 4 ELSE world
         /\ UNCHANGED <<phase, source, bone, parent, local, pivot, saved>>
EditPivot == /\ phase = "active" /\ pivot' = 1 - pivot
             /\ UNCHANGED <<phase, source, bone, parent, local, world, saved>>
Save == /\ phase = "active" /\ saved' = Binding
        /\ UNCHANGED <<phase, source, bone, parent, local, world, pivot>>
Restore == /\ phase = "active" /\ saved # <<>>
           /\ parent' = saved[1] /\ local' = saved[2] /\ pivot' = saved[3]
           /\ world' = (Axis(parent') + local') % 4
           /\ UNCHANGED <<phase, source, bone, saved>>
Overwrite == /\ phase = "active" /\ saved # <<>>
             /\ (parent \in {"plane","foreground"}) = (saved[1] \in {"plane","foreground"})
             /\ local' = saved[2] /\ world' = (Axis(parent) + local') % 4
             /\ UNCHANGED <<phase, source, bone, parent, pivot, saved>>
RecordOverwrite == /\ phase = "active" /\ parent = "joint" /\ saved # <<>>
                   /\ saved[1] \notin {"plane","foreground"} /\ phase' = "overwritten"
                   /\ saved' \in {<<local,draft,saved[2]>> : draft \in Angles}
                   /\ local' = saved[2] /\ world' = (bone + local') % 4
                   /\ UNCHANGED <<source, bone, parent, pivot>>
RecordInsert == /\ phase = "active" /\ parent = "joint" /\ phase' = "inserted"
                /\ saved' = <<local,local,local>>
                /\ UNCHANGED <<source, bone, parent, local, world, pivot>>
ReleaseHistory == /\ phase \in {"overwritten","inserted"} /\ phase' = "replaced"
                  /\ parent' = "world" /\ local' = world
                  /\ saved' = [i \in 1..3 |-> (bone + saved[i]) % 4]
                  /\ UNCHANGED <<source, bone, world, pivot>>
Replay == /\ phase \in {"replaced","draft","original"}
          /\ phase' \in CASE phase = "replaced" -> {"draft"}
                          [] phase = "draft" -> {"original","replaced"}
                          [] OTHER -> {"replaced"}
          /\ local' = saved[CASE phase' = "original" -> 1 [] phase' = "draft" -> 2 [] OTHER -> 3]
          /\ world' = local' /\ UNCHANGED <<source,bone,parent,pivot,saved>>
Next == ((Import \/ Reparent \/ Match \/ Turn \/ EditPivot \/ Save \/ Restore) /\ UNCHANGED camera)
        \/ ((Delete \/ UndoDelete \/ ReleaseActor \/ Overwrite) /\ UNCHANGED camera)
        \/ ((RecordOverwrite \/ RecordInsert \/ ReleaseHistory \/ Replay) /\ UNCHANGED camera)
        \/ Shoot
        \/ (phase = "rejected" /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Valid == /\ phase = "active" => source \in {"fbx","glb"}
         /\ phase = "rejected" => Binding = <<"world",0,0>> /\ saved = <<>>
WorldPose == world = (Axis(parent) + local) % 4
PreservesPose == [][(Reparent \/ EditPivot \/ ReleaseActor \/ ReleaseHistory) => world' = world]_vars
PreservesPlacement == [][(Delete \/ UndoDelete) => UNCHANGED Binding]_vars
PreservesParent == [][Overwrite => UNCHANGED <<parent,pivot>>]_vars
HistoryInWorld == [][ReleaseHistory => \A i \in 1..3 : saved'[i] = (Axis(parent) + saved[i]) % 4]_vars
InsertedHold == [][(phase = "inserted" /\ ReleaseHistory) => \A i \in 1..3 : saved'[i] = world]_vars
TracksJoint == [][Turn => world' = (IF parent = "joint" THEN (world+1) % 4 ELSE world)]_vars
TracksCamera == [][Shoot => world' = (IF parent \in CameraParents THEN (world+1) % 4 ELSE world)]_vars
=====================================================================
