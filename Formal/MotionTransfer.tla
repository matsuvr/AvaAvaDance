-------------------------- MODULE MotionTransfer --------------------------
EXTENDS Naturals
Tracks == {1,2}
Values == [Tracks -> {0,1}]
VARIABLES phase, op, before, file, live, temp, checked, compatible, invalid
vars == <<phase,op,before,file,live,temp,checked,compatible,invalid>>
Init == /\ phase = "start" /\ op \in {"save","load"}
        /\ live \in Values /\ file \in Values \cup {<<>>}
        /\ before = [live |-> live, file |-> file] /\ temp = <<>> /\ checked = {}
        /\ compatible \in BOOLEAN /\ invalid \in SUBSET Tracks
Stage == /\ phase = "start" /\ op = "save" /\ phase' = "temp" /\ temp' = live
         /\ UNCHANGED <<op,before,file,live,checked,compatible,invalid>>
Read == /\ phase = "start" /\ op = "load" /\ compatible /\ file # <<>>
        /\ phase' = "validating" /\ UNCHANGED <<op,before,file,live,temp,checked,compatible,invalid>>
Validate(t) == /\ phase = "validating" /\ t \notin checked \cup invalid
               /\ checked' = checked \cup {t} /\ UNCHANGED <<phase,op,before,file,live,temp,compatible,invalid>>
Publish == /\ phase = "temp" /\ file' = temp /\ temp' = <<>> /\ phase' = "done"
           /\ UNCHANGED <<op,before,live,checked,compatible,invalid>>
Apply == /\ phase = "validating" /\ checked = Tracks /\ live' = file /\ phase' = "done"
         /\ UNCHANGED <<op,before,file,temp,checked,compatible,invalid>>
Abort == /\ phase \in {"start","validating","temp"} /\ temp' = <<>> /\ phase' = "failed"
         /\ UNCHANGED <<op,before,file,live,checked,compatible,invalid>>
Next == Stage \/ Read \/ Publish \/ Apply \/ Abort \/ (\E t \in Tracks : Validate(t))
        \/ (phase \in {"done","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Atomic == phase # "done" => live = before.live /\ file = before.file
Saved == phase = "done" /\ op = "save" => file = before.live /\ live = before.live
Loaded == phase = "done" /\ op = "load" =>
          compatible /\ invalid = {} /\ live = before.file /\ file = before.file
NoTemporaryFile == phase \in {"done","failed"} => temp = <<>>
=========================================================================
