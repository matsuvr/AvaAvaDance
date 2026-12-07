------------------------- MODULE ProductionSession -------------------------
EXTENDS Integers, Sequences, TLC

Frames == 0..2
Cameras == 0..2
EmptyCuts == [f \in Frames |-> IF f = 0 THEN 0 ELSE -1]
Empty == [cuts |-> EmptyCuts, clip |-> -1, follow |-> FALSE, trace |-> 0, look |-> 0]
CameraAt(cuts, f) ==
    LET last == CHOOSE k \in 0..f : cuts[k] >= 0 /\
        \A n \in (k+1)..f : cuts[n] < 0
    IN cuts[last]
View(p, f, output, compare, before) ==
    <<CameraAt(p.cuts, f), p.follow, IF output THEN 0 ELSE p.trace,
      IF p.clip >= 0 /\ p.clip <= f THEN f-p.clip ELSE -1,
      IF compare /\ ~output THEN before ELSE p.look>>

VARIABLES project, stored, f, render, observed, loading, subject, comparing, baseline
vars == <<project, stored, f, render, observed, loading, subject, comparing, baseline>>
Display(p, at, output, compare, before) ==
    /\ project' = p /\ f' = at /\ render' = output
    /\ comparing' = compare /\ baseline' = before
    /\ observed' = View(p, at, output, compare, before)
Present(p, at, output) == Display(p, at, output, comparing, baseline)
Init == /\ subject \in {"cuts","audio","view","finish"} /\ project = Empty /\ stored = Empty /\ f = 0 /\ render = FALSE /\ loading = FALSE
        /\ comparing = FALSE /\ baseline = 0 /\ observed = View(Empty, 0, FALSE, FALSE, 0)
Edit(p) == /\ ~loading /\ ~render /\ Present(p, f, FALSE)
           /\ UNCHANGED <<stored, loading>>
Step == \/ subject = "cuts" /\ \E c \in Cameras : Edit([project EXCEPT !.cuts[f] = c])
        \/ subject = "cuts" /\ f > 0 /\ Edit([project EXCEPT !.cuts[f] = -1])
        \/ subject = "audio" /\ \E s \in {-1, 1} : Edit([project EXCEPT !.clip = s])
        \/ subject = "view" /\ Edit([project EXCEPT !.follow = ~@])
        \/ subject = "view" /\ \E t \in 0..2 : Edit([project EXCEPT !.trace = t])
        \/ /\ subject = "finish" /\ ~loading /\ ~render
           /\ \/ Display(project, f, FALSE, FALSE, project.look)
              \/ Display(project, f, FALSE, ~comparing, baseline)
              \/ \E l \in 0..2 : Display([project EXCEPT !.look = l], f, FALSE, FALSE, baseline)
           /\ UNCHANGED <<stored, loading>>
        \/ \E at \in Frames, output \in BOOLEAN :
              /\ ~loading /\ Present(project, at, output) /\ UNCHANGED <<stored, loading>>
        \/ /\ ~loading /\ ~render /\ stored' = project
           /\ UNCHANGED <<project, f, render, observed, loading, comparing, baseline>>
        \/ /\ ~loading /\ ~render /\ loading' = TRUE /\ UNCHANGED <<project, stored, f, render, observed, comparing, baseline>>
        \/ /\ loading /\ loading' = FALSE /\ Display(stored, 0, FALSE, FALSE, stored.look) /\ UNCHANGED stored
        \/ /\ loading /\ loading' = FALSE /\ UNCHANGED <<project, stored, f, render, observed, comparing, baseline>>
Next == Step /\ UNCHANGED subject
Spec == Init /\ [][Next]_vars
Consistent == observed = View(project, f, render, comparing, baseline)
ExportUsesWorkLook == render => observed[5] = project.look
HardCut == project.cuts[f] >= 0 => observed[1] = project.cuts[f]
ReferenceHidden == render => observed[3] = 0
AudioStartsAtZero == project.clip = f => observed[4] = 0
=============================================================================
