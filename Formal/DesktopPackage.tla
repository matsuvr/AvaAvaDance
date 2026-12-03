-------------------------- MODULE DesktopPackage --------------------------
EXTENDS Naturals
VARIABLES old, edited, stage, output, backup, phase
vars == <<old, edited, stage, output, backup, phase>>
Init == /\ old \in {0,1} /\ edited \in BOOLEAN /\ output = old /\ backup = 0
        /\ stage = 0 /\ phase = "build"
Build == /\ phase = "build" /\ stage' \in {0,2}
         /\ phase' = IF stage' = 2 THEN "ready" ELSE "failed"
         /\ UNCHANGED <<output,backup>>
MoveOld == /\ phase = "ready" /\ output # 0 /\ backup' = output /\ output' = 0 /\ phase' = "swap"
           /\ UNCHANGED stage
Swap == /\ (phase = "swap" \/ (phase = "ready" /\ output = 0))
        /\ output' = stage /\ stage' = 0 /\ phase' = "installed"
        /\ backup' = backup
Reject == /\ phase \in {"ready","swap"}
          /\ output' = IF phase = "swap" THEN backup ELSE output
          /\ backup' = 0 /\ stage' = 0 /\ phase' = "failed"
Finish == /\ phase = "installed" /\ phase' = "done"
          /\ backup' = IF edited THEN backup ELSE 0
          /\ UNCHANGED <<stage,output>>
Next == /\ UNCHANGED <<old,edited>>
        /\ (Build \/ MoveOld \/ Swap \/ Reject \/ Finish
            \/ (phase \in {"done","failed"} /\ UNCHANGED <<stage,output,backup,phase>>))
Spec == Init /\ [][Next]_vars
CompleteOrOld == /\ phase = "failed" => output = old
                 /\ phase = "done" => output = 2
PreserveDuringSwap == phase = "swap" => backup = old
KeepPreviousBuild == phase = "done" /\ edited => backup = old
===========================================================================
