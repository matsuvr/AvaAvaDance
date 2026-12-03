-------------------------- MODULE ProjectChooser --------------------------
EXTENDS Naturals
VARIABLES phase, dirty, owner, initial, remaining, savedAt, opened
vars == <<phase, dirty, owner, initial, remaining, savedAt, opened>>
Empty == <<0,0>>
OpenCall == 1
ClickCall == 2
OtherCall == 3
Calls == 1..3
Init == /\ phase = "check" /\ dirty \in BOOLEAN /\ owner = OpenCall
        /\ initial \in [Calls -> 0..2] /\ remaining = initial
        /\ savedAt = Empty /\ opened = Empty
Path(i) == <<i, initial[i] - remaining[i] + 1>>
Pop(i) == [remaining EXCEPT ![i] = @ - 1]
Check == /\ phase = "check" /\ phase' = IF dirty THEN "confirm" ELSE "pick"
         /\ UNCHANGED <<owner, remaining, savedAt, opened>>
Confirm == /\ phase = "confirm" /\ owner' = ClickCall
           /\ phase' \in {"saveAs", "writing", "pick", "done"}
           /\ UNCHANGED <<remaining, savedAt, opened>>
SaveAs == /\ phase = "saveAs"
          /\ IF remaining[owner] > 0
                THEN /\ savedAt' = Path(owner) /\ remaining' = Pop(owner) /\ phase' = "writing"
                ELSE /\ UNCHANGED <<remaining,savedAt>> /\ phase' = "done"
          /\ UNCHANGED <<owner, opened>>
Write == /\ phase = "writing" /\ phase' \in {"done", "pick"}
         /\ UNCHANGED <<owner, remaining, savedAt, opened>>
Pick == /\ phase = "pick" /\ phase' = "done"
        /\ IF remaining[owner] > 0
              THEN /\ opened' = Path(owner) /\ remaining' = Pop(owner)
              ELSE UNCHANGED <<opened,remaining>>
        /\ UNCHANGED <<owner,savedAt>>
Other == /\ remaining[OtherCall] > 0 /\ remaining' = Pop(OtherCall)
         /\ UNCHANGED <<phase,owner,savedAt,opened>>
Next == /\ UNCHANGED <<initial,dirty>>
        /\ (Check \/ Confirm \/ SaveAs \/ Write \/ Pick \/ Other \/ (phase = "done" /\ UNCHANGED vars))
Spec == Init /\ [][Next]_vars
Scoped == /\ (dirty => remaining[OpenCall] = initial[OpenCall])
          /\ (savedAt # Empty => dirty /\ savedAt = <<ClickCall,1>>)
          /\ (opened # Empty =>
                 /\ phase = "done"
                 /\ opened[1] = IF dirty THEN ClickCall ELSE OpenCall
                 /\ opened[2] = IF savedAt = Empty THEN 1 ELSE 2
                 /\ remaining[opened[1]] = initial[opened[1]] - opened[2])
===========================================================================
