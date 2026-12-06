-------------------------- MODULE MotionTransfer --------------------------
EXTENDS Naturals
Tracks == {1,2}
Values == [Tracks -> {0,1}]
Chains == {"left","right"}
VARIABLES phase, op, before, file, live, temp, checked, compatible, invalid, poseIK
vars == <<phase,op,before,file,live,temp,checked,compatible,invalid,poseIK>>
Init == /\ phase = "start" /\ op \in {"save","load","retarget","insertPose"}
        /\ live \in Values /\ file \in Values \cup {<<>>}
        /\ poseIK \in (IF op \in {"save","insertPose"}
                      THEN [disabled : SUBSET Chains, stored : SUBSET Chains, present : BOOLEAN]
                      ELSE {[disabled |-> {}, stored |-> {}, present |-> FALSE]})
        /\ ~poseIK.present => poseIK.stored = {}
        /\ before = [live |-> live, file |-> file, ik |-> poseIK] /\ temp = <<>> /\ checked = {}
        /\ compatible \in {"same","humanoid","missing"} /\ invalid \in SUBSET Tracks
Stage == /\ phase = "start" /\ op = "save" /\ phase' = "temp" /\ temp' = live
         /\ UNCHANGED <<op,before,file,live,checked,compatible,invalid,poseIK>>
CanRead == CASE op = "load" -> compatible = "same"
             [] op = "retarget" -> compatible = "humanoid"
             [] OTHER -> op = "insertPose" /\ compatible \in {"same","humanoid"}
Read == /\ phase = "start" /\ CanRead /\ file # <<>>
        /\ phase' = "validating" /\ UNCHANGED <<op,before,file,live,temp,checked,compatible,invalid,poseIK>>
Validate(t) == /\ phase = "validating" /\ t \notin checked \cup invalid
               /\ checked' = checked \cup {t} /\ UNCHANGED <<phase,op,before,file,live,temp,compatible,invalid,poseIK>>
Publish == /\ phase = "temp" /\ file' = temp /\ temp' = <<>> /\ phase' = "done"
           /\ poseIK' = [poseIK EXCEPT !.stored = poseIK.disabled, !.present = TRUE]
           /\ UNCHANGED <<op,before,live,checked,compatible,invalid>>
Apply == /\ phase = "validating" /\ checked = Tracks /\ live' = file /\ phase' = "done"
         /\ poseIK' = IF op = "insertPose"
                      THEN [poseIK EXCEPT !.disabled = IF compatible = "same" /\ poseIK.present
                                                      THEN poseIK.stored ELSE Chains]
                      ELSE poseIK
         /\ UNCHANGED <<op,before,file,temp,checked,compatible,invalid>>
Abort == /\ phase \in {"start","validating","temp"} /\ temp' = <<>> /\ phase' = "failed"
         /\ UNCHANGED <<op,before,file,live,checked,compatible,invalid,poseIK>>
Next == Stage \/ Read \/ Publish \/ Apply \/ Abort \/ (\E t \in Tracks : Validate(t))
        \/ (phase \in {"done","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Atomic == phase # "done" => live = before.live /\ file = before.file /\ poseIK = before.ik
Saved == phase = "done" /\ op = "save" => file = before.live /\ live = before.live /\ poseIK.present /\ poseIK.stored = before.ik.disabled
Loaded == phase = "done" /\ op \in {"load","retarget","insertPose"} =>
          CanRead /\ invalid = {} /\ live = before.file /\ file = before.file
PoseIK == phase = "done" /\ op = "insertPose" =>
          \A chain \in Chains : (chain \notin poseIK.disabled) =
                (compatible = "same" /\ before.ik.present /\ chain \notin before.ik.stored)
NoTemporaryFile == phase \in {"done","failed"} => temp = <<>>
=========================================================================
