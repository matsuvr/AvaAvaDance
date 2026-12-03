----------------------- MODULE WorkspacePreferences -----------------------
EXTENDS Integers

Pages == {"files", "output"}
OutputValues == 0..2
ValidOutput == 0..1

VARIABLES page, saved, draft
vars == <<page, saved, draft>>

Init ==
    /\ page = "closed"
    /\ saved \in [remember : BOOLEAN, output : ValidOutput]
    /\ draft = saved

Open(p) == /\ page = "closed"
           /\ page' = p
           /\ draft' = saved
           /\ UNCHANGED saved

Select(p) == /\ page \in Pages
             /\ page' = p
             /\ UNCHANGED <<saved, draft>>

EditFile == /\ page = "files"
            /\ draft' = [draft EXCEPT !.remember = ~@]
            /\ UNCHANGED <<page, saved>>

EditOutput(n) == /\ page = "output"
                 /\ draft' = [draft EXCEPT !.output = n]
                 /\ UNCHANGED <<page, saved>>

Cancel == /\ page \in Pages
          /\ page' = "closed"
          /\ draft' = saved
          /\ UNCHANGED saved

Save == /\ page \in Pages
        /\ IF draft.output \in ValidOutput
              THEN /\ saved' = draft
                   /\ page' = "closed"
                   /\ UNCHANGED draft
              ELSE /\ page' = "output"
                   /\ UNCHANGED <<saved, draft>>

Next == (\E p \in Pages : Open(p) \/ Select(p))
         \/ EditFile \/ (\E n \in OutputValues : EditOutput(n)) \/ Cancel \/ Save
Spec == Init /\ [][Next]_vars

ValidCommit == saved \in [remember : BOOLEAN, output : ValidOutput]
ClosedHasNoDraft == page = "closed" => saved = draft
SaveCommitsDraft == [][(saved' # saved) => (saved' = draft /\ page' = "closed")]_vars
=============================================================================
