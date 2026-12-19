--------------------------- MODULE ProjectJobs ---------------------------
EXTENDS Naturals
VARIABLES job, phase, scene, project, movie, view, before, staged, canceled, conflict, savedScene, bone, fileBone
vars == <<job, phase, scene, project, movie, view, before, staged, canceled, conflict, savedScene, bone, fileBone>>
Jobs == {"save","open","movie","bake","preview"}
Values == {0,1}
Empty == 2
Files == Values \cup {Empty}
Selections == {"none", "default", "selected"}
Snapshot == [scene |-> scene, project |-> project, movie |-> movie, view |-> view, saved |-> savedScene,
             bone |-> bone, fileBone |-> fileBone]
Init == /\ scene \in Values /\ view \in Values /\ project \in Files /\ movie \in Files
        /\ bone \in Selections /\ fileBone \in (IF project = Empty THEN {"none"} ELSE Selections)
        /\ savedScene \in Values /\ job = "none" /\ phase = "idle" /\ before = Snapshot
        /\ staged = Empty /\ canceled = FALSE /\ conflict = FALSE
Begin(j) == /\ phase = "idle" /\ (j = "open" => project # Empty)
            /\ phase' = "working" /\ job' = j /\ before' = Snapshot
            /\ UNCHANGED <<scene, project, movie, view, staged, canceled, conflict>>
Prepare == /\ phase = "working" /\ ~canceled
           /\ phase' = "prepared"
           /\ staged' = CASE job = "open" -> project [] job = "bake" -> 1 - scene [] OTHER -> scene
           /\ view' = IF job \in {"movie","bake","preview"} THEN 1 - view ELSE view
           /\ scene' = IF job = "open" THEN project ELSE scene
           /\ UNCHANGED <<job, project, movie, before, canceled, conflict>>
Interrupt == /\ phase \in {"working","prepared"} /\ job # "preview" /\ ~canceled
             /\ canceled' = TRUE
             /\ UNCHANGED <<job, phase, scene, project, movie, view, before, staged, conflict>>
InvalidateBake == /\ job = "bake" /\ phase = "prepared" /\ ~conflict
                  /\ scene' = 1 - scene /\ conflict' = TRUE
                  /\ UNCHANGED <<job, phase, project, movie, view, before, staged, canceled>>
Commit == /\ phase = "prepared" /\ ~canceled /\ ~conflict
          /\ project' = IF job = "save" THEN staged ELSE project
          /\ movie' = IF job = "movie" THEN staged ELSE movie
          /\ scene' = IF job = "bake" THEN staged ELSE scene
          /\ phase' = "committed" /\ staged' = Empty /\ view' = before.view
          /\ UNCHANGED <<job, before, canceled, conflict>>
Abort == /\ phase \in {"working","prepared"}
         /\ phase' = "aborted" /\ staged' = Empty /\ view' = before.view
         /\ scene' = IF job = "open" THEN before.scene ELSE scene
         /\ UNCHANGED <<job, project, movie, before, canceled, conflict>>
Release == /\ phase \in {"committed","aborted"}
           /\ phase' = "idle" /\ job' = "none" /\ canceled' = FALSE /\ conflict' = FALSE
           /\ UNCHANGED <<scene, project, movie, view, before, staged>>
Edit == /\ phase = "idle" /\ scene' = 1 - scene
        /\ UNCHANGED <<job, phase, project, movie, view, before, staged, canceled, conflict>>
Advance == /\ (Prepare \/ Commit \/ Abort \/ Release)
           /\ savedScene' = IF phase' = "committed" /\ job \in {"save","open"} THEN staged ELSE savedScene
           /\ fileBone' = IF phase' = "committed" /\ job = "save" THEN bone ELSE fileBone
           /\ bone' = CASE job = "open" /\ phase' = "prepared" -> "default"
                         [] job = "open" /\ phase' = "committed" -> fileBone
                         [] phase' = "aborted" -> before.bone
                         [] OTHER -> bone
Next == Advance \/ (/\ ((\E j \in Jobs : Begin(j)) \/ Edit \/ Interrupt \/ InvalidateBake)
                    /\ UNCHANGED <<savedScene, bone, fileBone>>)
Spec == Init /\ [][Next]_vars /\ WF_vars(Advance)
TypeOK == /\ scene \in Values /\ view \in Values /\ project \in Files /\ movie \in Files
          /\ (phase = "idle" <=> job = "none")
          /\ (phase = "prepared" <=> staged \in Values)
NoEarlyPublication == phase \in {"working","prepared","aborted"} =>
                      project = before.project /\ movie = before.movie
RolledBack == phase = "aborted" =>
              scene = (IF conflict THEN 1 - before.scene ELSE before.scene) /\ bone = before.bone
CleanExit == phase \in {"aborted","committed"} => view = before.view /\ staged = Empty
Selection == phase # "idle" =>
    /\ fileBone = (IF job = "save" /\ phase = "committed" THEN before.bone ELSE before.fileBone)
    /\ bone = (CASE job = "open" /\ phase = "prepared" -> "default"
                 [] job = "open" /\ phase = "committed" -> before.fileBone
                 [] OTHER -> before.bone)
PreviewIsReadOnly == job = "preview" => scene = before.scene /\ savedScene = before.saved
                                        /\ project = before.project /\ movie = before.movie
Published == phase = "committed" =>
    /\ ~canceled /\ ~conflict
    /\ project = (IF job = "save" THEN before.scene ELSE before.project)
    /\ movie = (IF job = "movie" THEN before.scene ELSE before.movie)
    /\ scene = (CASE job = "open" -> before.project [] job = "bake" -> 1-before.scene [] OTHER -> before.scene)
ReleasesWorkspace == (phase # "idle") ~> (phase = "idle")
SavedBaseline == /\ (phase = "committed" /\ job \in {"save","open"} => scene = savedScene)
                 /\ (phase # "idle" /\ ~(phase = "committed" /\ job \in {"save","open"}) =>
                        savedScene = before.saved)
=========================================================================
