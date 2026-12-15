----------------------- MODULE WorkspacePreferences -----------------------
EXTENDS Integers

Pages == {"files", "output", "advanced", "integrations"}
GpuFeatures == {"inbetween", "suggestion"}
OutputValues == 0..2
ValidOutput == 0..1
Preferences == [remember : BOOLEAN, output : ValidOutput, gpu : [GpuFeatures -> BOOLEAN], mcp : BOOLEAN]

VARIABLES page, saved, draft, submitted
vars == <<page, saved, draft, submitted>>

Init ==
    /\ page = "closed" /\ submitted = FALSE
    /\ saved \in Preferences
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

EditMcp == /\ page = "integrations"
           /\ draft' = [draft EXCEPT !.mcp = ~@]
           /\ UNCHANGED <<page, saved>>

EditGpu(f) == /\ page = "advanced"
              /\ draft' = [draft EXCEPT !.gpu[f] = ~@]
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

Next == \/ submitted' = TRUE /\ Save
        \/ /\ submitted' = FALSE
           /\ ((\E p \in Pages : Open(p) \/ Select(p))
               \/ (\E f \in GpuFeatures : EditGpu(f)) \/ EditFile \/ EditMcp
               \/ (\E n \in OutputValues : EditOutput(n)) \/ Cancel)
Spec == Init /\ [][Next]_vars

ValidCommit == saved \in Preferences
ClosedHasNoDraft == page = "closed" => saved = draft
SaveCommitsDraft == [][
    /\ IF submitted' /\ draft.output \in ValidOutput
       THEN saved' = draft /\ page' = "closed"
       ELSE UNCHANGED saved
    /\ (submitted' /\ draft.output \notin ValidOutput => page' = "output" /\ UNCHANGED draft)
    /\ (page # "closed" /\ page' # page /\ page' # "closed" => UNCHANGED draft)
]_vars
=============================================================================
