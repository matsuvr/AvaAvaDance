-------------------------- MODULE MotionTransfer --------------------------
EXTENDS Naturals
Tracks == {1,2}
Values == [keys : [Tracks -> {0,1}], id : {1,2}]
Workspace == [keys : [Tracks -> {0,1}], id : {1,2}, otherDraft : SUBSET {"avatar","composition"}, camera : {1,2}]
Chains == {"left","right"}
HumanImports == {"loadHuman","insertHuman"}
PoseImports == {"insertPose","draftPose"}
VARIABLES phase, op, before, file, live, temp, checked, compatible, invalid, poseIK
vars == <<phase,op,before,file,live,temp,checked,compatible,invalid,poseIK>>
Init == /\ phase = "start" /\ op \in {"save","load","retarget"} \cup HumanImports \cup PoseImports
        /\ live \in (IF op \in {"load","loadHuman"} THEN Workspace ELSE Values)
        /\ file \in Values \cup {<<>>}
        /\ poseIK \in (IF op \in PoseImports \cup {"save"}
                      THEN [disabled : SUBSET Chains, stored : SUBSET Chains, present : BOOLEAN]
                      ELSE {[disabled |-> {}, stored |-> {}, present |-> FALSE]})
        /\ ~poseIK.present => poseIK.stored = {}
        /\ before = [live |-> live, file |-> file, ik |-> poseIK] /\ temp = <<>> /\ checked = {}
        /\ compatible \in (IF op \in HumanImports
                           THEN {"validSkeleton","missingBones","invalidAvatar","muscles","rootOnly","camera"}
                           ELSE IF op = "load" THEN {"same","sameNameOtherRig","singleCamera","missing"}
                           ELSE {"same","humanoid","missing"})
        /\ invalid \in SUBSET Tracks
Stage == /\ phase = "start" /\ op = "save" /\ phase' = "temp" /\ temp' = live
         /\ UNCHANGED <<op,before,file,live,checked,compatible,invalid,poseIK>>
CanRead == CASE op = "load" -> compatible \in {"same","singleCamera"}
             [] op = "retarget" -> compatible = "humanoid"
             [] op \in HumanImports -> compatible \in {"validSkeleton","muscles"}
             [] OTHER -> op \in PoseImports /\ compatible \in {"same","humanoid"}
Read == /\ phase = "start" /\ CanRead /\ file # <<>>
        /\ phase' = "validating" /\ UNCHANGED <<op,before,file,live,temp,checked,compatible,invalid,poseIK>>
Validate(t) == /\ phase = "validating" /\ t \notin checked \cup invalid
               /\ checked' = checked \cup {t} /\ UNCHANGED <<phase,op,before,file,live,temp,compatible,invalid,poseIK>>
Publish == /\ phase = "temp" /\ file' = temp /\ temp' = <<>> /\ phase' = "done"
           /\ poseIK' = [poseIK EXCEPT !.stored = poseIK.disabled, !.present = TRUE]
           /\ UNCHANGED <<op,before,live,checked,compatible,invalid>>
Imported == IF compatible = "singleCamera" THEN [live EXCEPT !.keys = file.keys, !.camera = 1]
            ELSE [live EXCEPT !.keys = file.keys]
Apply == /\ phase = "validating" /\ checked = Tracks /\ live' = Imported /\ phase' = "done"
         /\ poseIK' = IF op \in PoseImports
                      THEN [poseIK EXCEPT !.disabled = IF compatible = "same" /\ poseIK.present
                                                      THEN poseIK.stored ELSE Chains]
                      ELSE poseIK
         /\ UNCHANGED <<op,before,file,temp,checked,compatible,invalid>>
Abort == /\ phase \in {"start","validating","temp"} /\ temp' = <<>> /\ phase' = "failed"
         /\ UNCHANGED <<op,before,file,live,checked,compatible,invalid,poseIK>>
Undo == /\ op \in {"load","loadHuman"} /\ phase = "done" /\ phase' = "undone" /\ live' = before.live
        /\ UNCHANGED <<op,before,file,temp,checked,compatible,invalid,poseIK>>
Redo == /\ op \in {"load","loadHuman"} /\ phase = "undone" /\ phase' = "done" /\ live' = Imported
        /\ UNCHANGED <<op,before,file,temp,checked,compatible,invalid,poseIK>>
Next == Stage \/ Read \/ Publish \/ Apply \/ Abort \/ Undo \/ Redo \/ (\E t \in Tracks : Validate(t))
        \/ (phase \in {"done","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Atomic == phase # "done" => live = before.live /\ file = before.file /\ poseIK = before.ik
Saved == phase = "done" /\ op = "save" => file = before.live /\ live = before.live /\ poseIK.present /\ poseIK.stored = before.ik.disabled
HumanValidated == op \in HumanImports /\ compatible \in {"missingBones","invalidAvatar","rootOnly","camera"} =>
                  phase \in {"start","failed"} /\ checked = {}
Loaded == phase = "done" /\ op # "save" =>
          CanRead /\ invalid = {} /\ live.keys = before.file.keys /\ file = before.file
TrackIdentity == live.id = before.live.id
Overwrite == /\ (op \in {"load","loadHuman"} => live.otherDraft = before.live.otherDraft)
             /\ (compatible = "sameNameOtherRig" => phase \in {"start","failed"} /\ checked = {})
             /\ (compatible = "singleCamera" /\ phase = "done" => live.camera = 1)
PoseIK == phase = "done" /\ op \in PoseImports =>
          \A chain \in Chains : (chain \notin poseIK.disabled) =
                (compatible = "same" /\ before.ik.present /\ chain \notin before.ik.stored)
NoTemporaryFile == phase \in {"done","failed"} => temp = <<>>
=========================================================================
