------------------------- MODULE ProductionSession -------------------------
EXTENDS Integers, Sequences, TLC

Frames == 0..2
Cameras == 0..2
EmptyCuts == [f \in Frames |-> IF f = 0 THEN 0 ELSE -1]
Empty == [cuts |-> EmptyCuts, focus |-> [c \in Cameras |-> 0], clip |-> -1, follow |-> FALSE, trace |-> 0, look |-> 0, aaEnabled |-> TRUE,
          draft |-> -1, projection |-> FALSE, backdrop |-> FALSE]
Antialias(look, enabled, output) == IF ~enabled THEN "off"
                            ELSE CASE look = 1 -> "FXAA" [] look = 2 -> "SMAA" [] look = 3 -> IF output = "still" THEN "SMAA" ELSE "TAA"
                                 [] OTHER -> "standard"
CameraAt(cuts, f) ==
    LET last == CHOOSE k \in 0..f : cuts[k] >= 0 /\
        \A n \in (k+1)..f : cuts[n] < 0
    IN cuts[last]
View(p, f, output, compare, before) ==
    <<CameraAt(p.cuts, f), p.follow, IF output # "edit" THEN 0 ELSE p.trace,
      IF p.clip >= 0 /\ p.clip <= f THEN f-p.clip ELSE -1,
      IF compare /\ output = "edit" THEN before ELSE IF output = "edit" /\ p.draft >= 0 THEN p.draft ELSE p.look,
      Antialias(IF compare /\ output = "edit" THEN before ELSE p.look, p.aaEnabled, output),
      p.focus[CameraAt(p.cuts, f)], IF p.projection \/ p.backdrop THEN f ELSE -1>>

VARIABLES project, stored, f, render, observed, loading, subject, comparing, baseline, selected, trim
vars == <<project, stored, f, render, observed, loading, subject, comparing, baseline, selected, trim>>
Display(p, at, output, compare, before) ==
    /\ project' = p /\ f' = at /\ render' = output
    /\ comparing' = compare /\ baseline' = before
    /\ observed' = View(p, at, output, compare, before)
Present(p, at, output) == Display(p, at, output, comparing, baseline)
Init == /\ subject \in {"cuts","audio","view","finish","lens","draft","screen"} /\ project = Empty /\ stored = Empty /\ f = 0 /\ render = "edit" /\ loading = FALSE
        /\ selected = 0 /\ trim = <<>>
        /\ comparing = FALSE /\ baseline = 0 /\ observed = View(Empty, 0, "edit", FALSE, 0)
Edit(p) == /\ ~loading /\ render = "edit" /\ Present(p, f, "edit")
           /\ UNCHANGED <<stored, loading>>
Step == \/ subject = "lens" /\ Edit([project EXCEPT !.focus[selected] = 1-@])
        \/ subject = "lens" /\ f = 1 /\ Edit([project EXCEPT !.cuts[1] = 1])
        \/ subject = "cuts" /\ f > 0 /\ project.cuts[f] = -1 /\
              Edit([project EXCEPT !.cuts[f] = CameraAt(project.cuts, f)])
        \/ subject = "cuts" /\ \E c \in Cameras : Edit([project EXCEPT !.cuts[f] = c])
        \/ subject = "cuts" /\ f > 0 /\ Edit([project EXCEPT !.cuts[f] = -1])
        \/ subject = "audio" /\ \E s \in {-1, 1} : Edit([project EXCEPT !.clip = s])
        \/ subject = "view" /\ Edit([project EXCEPT !.follow = ~@])
        \/ subject = "view" /\ \E t \in 0..2 : Edit([project EXCEPT !.trace = t])
        \/ subject = "finish" /\ Edit([project EXCEPT !.aaEnabled = ~@])
        \/ subject = "draft" /\ Edit([project EXCEPT !.draft = 1-project.look])
        \/ subject = "draft" /\ project.draft >= 0 /\ Edit([project EXCEPT !.look = project.draft, !.draft = -1])
        \/ subject = "screen" /\ Edit([project EXCEPT !.backdrop = ~@])
        \/ subject = "screen" /\ Edit([project EXCEPT !.projection = ~@])
        \/ /\ subject = "finish" /\ ~loading /\ render = "edit"
           /\ \/ Display(project, f, "edit", FALSE, project.look)
              \/ Display(project, f, "edit", ~comparing, baseline)
              \/ \E l \in 0..3 : Display([project EXCEPT !.look = l], f, "edit", FALSE, baseline)
           /\ UNCHANGED <<stored, loading>>
        \/ \E at \in Frames, output \in {"edit", "still", "movie"} :
              /\ ~loading /\ Present(project, at, output) /\ UNCHANGED <<stored, loading>>
        \/ /\ ~loading /\ render = "edit" /\ stored' = project
           /\ UNCHANGED <<project, f, render, observed, loading, comparing, baseline>>
        \/ /\ ~loading /\ render = "edit" /\ loading' = TRUE /\ UNCHANGED <<project, stored, f, render, observed, comparing, baseline>>
        \/ /\ loading /\ loading' = FALSE /\ Display(stored, 0, "edit", FALSE, stored.look) /\ UNCHANGED stored
        \/ /\ loading /\ loading' = FALSE /\ UNCHANGED <<project, stored, f, render, observed, comparing, baseline>>
ChooseCamera == /\ subject = "lens" /\ ~loading /\ render = "edit" /\ selected' \in Cameras
                /\ UNCHANGED <<project, stored, f, render, observed, loading, comparing, baseline, trim>>
Movable(i, j) == /\ i \in 1..2 /\ j \in 1..2 /\ project.cuts[i] >= 0 /\ project.cuts[j] < 0
                  /\ \A k \in 1..2 : (i < k /\ k < j) \/ (j < k /\ k < i) => project.cuts[k] < 0
Move(i, j) == [project EXCEPT !.cuts[i] = -1, !.cuts[j] = project.cuts[i]]
TrimStep == /\ subject = "cuts" /\ ~loading /\ render = "edit" /\ UNCHANGED selected
            /\ \/ /\ UNCHANGED <<project, stored, f, render, observed, loading, comparing, baseline>>
                  /\ IF trim = <<>> THEN \E i,j \in 1..2 : Movable(i,j) /\ trim' = <<i,j>>
                     ELSE trim' = <<>>
               \/ /\ trim # <<>> /\ trim' = <<>> /\ Edit(Move(trim[1], trim[2]))
Next == /\ UNCHANGED subject
        /\ \/ trim = <<>> /\ Step /\ UNCHANGED <<selected, trim>>
           \/ ChooseCamera
           \/ TrimStep
Spec == Init /\ [][Next]_vars
Consistent == observed = View(project, f, render, comparing, baseline)
ProjectionSynced == project.projection => observed[8] = f
PendingLook == render = "edit" /\ project.draft >= 0 => observed[5] = project.draft
RestoreDraft == [][loading /\ ~loading' => project'.draft = stored.draft \/ UNCHANGED project]_vars
ExportUsesWorkLook == render # "edit" => observed[5] = project.look
AntialiasSelection == /\ (~project.aaEnabled => observed[6] = "off")
                      /\ (render # "edit" => observed[6] = Antialias(project.look, project.aaEnabled, render))
                      /\ (render = "edit" /\ comparing => observed[6] = Antialias(baseline, project.aaEnabled, render))
TrimIsPreview == trim # <<>> => Movable(trim[1], trim[2]) /\ ~loading /\ render = "edit"
LensFollowsCut == observed[7] = project.focus[CameraAt(project.cuts, f)]
EditOnlySelectedLens == [][\A c \in Cameras : c # selected => project'.focus[c] = project.focus[c] \/ loading]_vars
TrimAtomic == [][trim # <<>> => project' = project \/ project' = Move(trim[1],trim[2])]_vars
HardCut == project.cuts[f] >= 0 => observed[1] = project.cuts[f]
ReferenceHidden == render # "edit" => observed[3] = 0
AudioStartsAtZero == project.clip = f => observed[4] = 0
=============================================================================
