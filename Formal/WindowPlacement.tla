------------------------ MODULE WindowPlacement ------------------------
EXTENDS Integers, TLC
VARIABLES sample, phase, disk, legacy, previous, candidate, published, ready, shown, protected
vars == <<sample, phase, disk, legacy, previous, candidate, published, ready, shown, protected>>
Restore(current,old) == IF current = "missing" THEN old ELSE current
Min(a,b) == IF a < b THEN a ELSE b
Max(a,b) == IF a > b THEN a ELSE b
Scale(n,old,new) == (2*n*new + old) \div (2*old)
Axis(work,offset,size,old,new,center) ==
    LET extent == Max(1,Min(work,Scale(size,old,new)))
        room == work - extent
        pos == IF center THEN room \div 2 ELSE Min(room,Scale(Max(0,offset),old,new))
    IN <<"window",work,offset,size,old,new,IF center THEN 1 ELSE 0,pos,extent>>
Init ==
    /\ \E work \in {5,10}, offset \in {-2,0,3,10}, size \in {1,5,12},
          old,new \in {2,3,4}, center \in BOOLEAN : sample = Axis(work,offset,size,old,new,center)
    /\ phase = "opening" /\ disk \in {"missing","invalid","normal","maximized"}
    /\ legacy \in {"missing","normal","maximized"}
    /\ previous = Restore(disk,legacy) /\ candidate \in {"normal","maximized"} /\ published = FALSE
    /\ ready = FALSE /\ shown = candidate /\ protected = "unlocked"
Open == /\ phase = "opening" /\ phase' = "windowed" /\ ready' \in BOOLEAN
        /\ UNCHANGED <<disk,published,shown,protected>>
Save == \E written \in BOOLEAN :
    /\ (written => ready /\ phase = "windowed")
    /\ disk' = IF written THEN shown ELSE disk
    /\ published' = (published \/ written)
BeginFullscreen == /\ phase = "windowed" /\ Save
                   /\ phase' = "entering" /\ protected' = disk'
                   /\ UNCHANGED <<ready,shown>>
ApplyFullscreen == /\ phase = "entering" /\ phase' \in {"fullscreen","restoring"}
                   /\ shown' = IF phase' = "fullscreen" THEN "fullscreen" ELSE "unsettled"
                   /\ UNCHANGED <<disk,published,ready,protected>>
RequestRestore == /\ phase \in {"fullscreen","restoreFailed"} /\ phase' = "restoring"
                  /\ UNCHANGED <<disk,published,ready,shown,protected>>
RestoreWindow == /\ phase = "restoring" /\ phase' \in {"windowed","restoreFailed"}
                 /\ shown' = IF phase' = "windowed" THEN candidate ELSE "unsettled"
                 /\ protected' = IF phase' = "windowed" THEN "unlocked" ELSE protected
                 /\ UNCHANGED <<disk,published,ready>>
Close == /\ phase \in {"opening","windowed","fullscreen","restoreFailed"} /\ phase' = "done"
         /\ Save /\ UNCHANGED <<ready,shown,protected>>
Next == /\ UNCHANGED <<sample,legacy,previous,candidate>>
        /\ (Open \/ BeginFullscreen \/ ApplyFullscreen \/ RequestRestore \/ RestoreWindow \/ Close \/
            (phase = "done" /\ UNCHANGED <<phase,disk,published,ready,shown,protected>>))
Spec == Init /\ [][Next]_vars
PlacementSafe == /\ sample[9] >= 1 /\ sample[8] >= 0 /\ sample[8]+sample[9] <= sample[2]
                 /\ Restore(disk,legacy) = (IF published THEN candidate ELSE previous)
                 /\ (published => disk = candidate)
                 /\ (published => ready)
FullscreenSafe == /\ (phase \in {"entering","fullscreen","restoring","restoreFailed"} => protected # "unlocked")
                  /\ (protected # "unlocked" => disk = protected)
                  /\ (phase = "windowed" => shown = candidate /\ protected = "unlocked")
Replay == IF phase = "opening" /\ previous = "missing" /\ candidate = "normal" THEN PrintT(sample) ELSE TRUE
WorkspaceSample(preset, viewport, dock, width) ==
    LET p == Max(0, Min(3, preset))
        v == Max(33, Min(73, viewport))
        d == Max(220, Min(380, dock))
        stacked == p = 2 \/ width < 760
    IN <<"layout", preset, viewport, dock, width, p, v, d,
        IF stacked THEN 1 ELSE 0, IF p \in {1, 3} THEN Max(67, v) ELSE v>>
WorkspaceReplay ==
    IF phase = "opening" /\ previous = "missing" /\ candidate = "normal" /\ sample = Axis(5,0,1,2,2,TRUE)
    THEN \A preset \in {-1,0,1,2,3,4}, viewport \in {32,33,58,67,73,74},
            dock \in {219,220,270,380,381}, width \in {359,759,760,1280} :
        PrintT(WorkspaceSample(preset, viewport, dock, width))
    ELSE TRUE
========================================================================
