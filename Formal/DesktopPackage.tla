-------------------------- MODULE DesktopPackage --------------------------
EXTENDS Naturals
VARIABLES old, edited, inputClean, publishClean, stage, output, backup, phase
vars == <<old, edited, inputClean, publishClean, stage, output, backup, phase>>
Init == /\ old \in {0,1} /\ edited \in BOOLEAN /\ output = old /\ backup = 0
        /\ inputClean \in BOOLEAN /\ publishClean \in BOOLEAN
        /\ stage = 0 /\ phase = "preflight"
Preflight == /\ phase = "preflight" /\ phase' = (IF inputClean THEN "build" ELSE "failed")
             /\ UNCHANGED <<stage,output,backup>>
Build == /\ phase = "build" /\ stage' \in (IF publishClean THEN {0,2} ELSE {0})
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
Next == /\ UNCHANGED <<old,edited,inputClean,publishClean>>
        /\ (Preflight \/ Build \/ MoveOld \/ Swap \/ Reject \/ Finish
            \/ (phase \in {"done","failed"} /\ UNCHANGED <<stage,output,backup,phase>>))
Spec == Init /\ [][Next]_vars
CompleteOrOld == /\ phase = "failed" => output = old
                 /\ phase = "done" => output = 2
PreserveDuringSwap == phase = "swap" => backup = old
KeepPreviousBuild == phase = "done" /\ edited => backup = old
OnlyCleanBuildPublished == phase \in {"ready","swap","installed","done"} => inputClean /\ publishClean
===========================================================================
