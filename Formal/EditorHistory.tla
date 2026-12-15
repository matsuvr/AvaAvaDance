-------------------------- MODULE EditorHistory --------------------------
EXTENDS Naturals, Sequences
CONSTANT HistoryDepth
VARIABLES scene, undo, redo, saved
vars == <<scene, undo, redo, saved>>
Frames == 0..2
Outside == 3
Empty == [split |-> FALSE, muted |-> FALSE, base |-> {0}, guards |-> {}, materials |-> {},
          keys |-> <<{}, {}>>, placement |-> <<Outside, 0, 1, 2>>]
Source(s, clip) == IF clip = 0 \/ s.split THEN clip ELSE 1
Visible(s, clip) == s.keys[Source(s, clip)]
Played(s, clip) == IF s.muted THEN {} ELSE Visible(s, clip)
Top(stack) == stack[Len(stack)]
Pop(stack) == SubSeq(stack, 1, Len(stack) - 1)
Init == /\ scene = Empty /\ undo = <<>> /\ redo = <<>> /\ saved = <<>>

Commit(next) == /\ next # scene /\ Len(undo) < HistoryDepth
                /\ scene' = next /\ redo' = <<>>
                /\ undo' = Append(undo, [before |-> scene, after |-> next])
Edit(clips, at, put) ==
    LET touched == {Source(scene, c) : c \in clips}
        keys == [i \in 1..2 |-> IF i \notin touched THEN scene.keys[i]
                 ELSE IF put THEN scene.keys[i] \cup {at} ELSE scene.keys[i] \ {at}]
        base == IF 0 \notin touched THEN scene.base ELSE IF put THEN scene.base \cup {at}
                ELSE IF at = 0 THEN scene.base ELSE scene.base \ {at}
        guards == IF 0 \in touched THEN scene.guards \ {at} ELSE scene.guards
    IN Commit([scene EXCEPT !.keys = keys, !.base = base, !.guards = guards, !.materials = @ \cap base])
Stretch ==
    LET scaled(keys) == {2 * f : f \in keys}
    IN /\ scaled(scene.base) \subseteq Frames
       /\ Commit([scene EXCEPT !.base = scaled(@), !.guards = scaled(@), !.materials = scaled(@)])
Fork == /\ ~scene.split
        /\ Commit([scene EXCEPT !.split = TRUE, !.keys[2] = scene.keys[1]])
RemoveLastPlacement == /\ ~scene.muted /\ scene.keys[1] # {}
                       /\ Commit([scene EXCEPT !.muted = TRUE])
PasteColumn(at) ==
    LET local == scene.placement[at + 1]
    IN /\ ~scene.muted /\ local \in Frames
       /\ Commit([scene EXCEPT !.base = @ \cup {at}, !.guards = @ \ {at}, !.keys[1] = @ \cup {local}])
Undo == /\ undo # <<>> /\ scene' = Top(undo).before
        /\ redo' = Append(redo, Top(undo)) /\ undo' = Pop(undo)
Redo == /\ redo # <<>> /\ scene' = Top(redo).after
        /\ undo' = Append(undo, Top(redo)) /\ redo' = Pop(redo)
Ripple(at, duration) ==
    LET moved(keys) == {IF f >= at THEN f + duration ELSE f : f \in keys}
        local == scene.placement[at + 1]
        hold == [i \in 1..duration |-> local]
        placement == SubSeq(scene.placement, 1, at) \o hold \o SubSeq(scene.placement, at + 1, Len(scene.placement))
        left == IF at > 0 /\ at - 1 \notin scene.base THEN {at - 1} ELSE {}
        right == IF at \notin scene.base /\ at + duration \in Frames THEN {at + duration} ELSE {}
    IN /\ at + duration - 1 \in Frames /\ moved(scene.base) \subseteq Frames
       /\ Commit([scene EXCEPT !.base = moved(scene.base) \cup {0, at} \cup left \cup right,
                  !.guards = moved(scene.guards) \cup left \cup right,
                  !.materials = moved(scene.materials) \cup {at},
                  !.placement = placement])
ReplaceDocument == /\ scene' = Empty /\ undo' = <<>> /\ redo' = <<>>
Archive(s) == [base |-> s.base, guards |-> s.guards \cap s.base, materials |-> s.materials,
               layers |-> s.keys, split |-> s.split, muted |-> s.muted, placement |-> s.placement]
Restore(p) == [base |-> p.base, guards |-> p.guards \cap p.base, materials |-> p.materials,
               keys |-> p.layers, split |-> p.split, muted |-> p.muted, placement |-> p.placement]
Save == /\ saved = <<>>
        /\ saved' = [file |-> Archive(scene), expected |-> scene, edited |-> FALSE]
        /\ UNCHANGED <<scene, undo, redo>>
Reopened == [reopened |-> TRUE]
Pending == saved # <<>> /\ saved # Reopened
Reopen == /\ Pending /\ scene' = Restore(saved.file) /\ undo' = <<>> /\ redo' = <<>> /\ saved' = Reopened
EditKeys == \E clips \in SUBSET {0,1,2}, at \in Frames, put \in BOOLEAN : Edit(clips, at, put)
Editing == EditKeys \/ (\E at \in Frames, duration \in 1..2 : Ripple(at, duration))
           \/ Fork \/ Undo \/ Redo \/ ReplaceDocument \/ Stretch \/ RemoveLastPlacement \/ (\E at \in Frames : PasteColumn(at))
Next == \/ saved = <<>> /\ Editing /\ UNCHANGED saved
        \/ Save \/ Reopen
        \/ Pending /\ ~saved.edited /\ EditKeys /\ saved' = [saved EXCEPT !.edited = TRUE]
        \/ saved = Reopened /\ UNCHANGED vars
Spec == Init /\ [][Next]_vars
WellFormed == /\ scene.split \in BOOLEAN /\ scene.keys \in [1..2 -> SUBSET Frames]
              /\ 0 \in scene.base /\ scene.base \subseteq Frames /\ (~scene.split => scene.keys[2] = {})
              /\ scene.guards \subseteq scene.base
              /\ scene.materials \subseteq (scene.base \ scene.guards)
Chain(stack) == \A i \in 1..(Len(stack)-1) : stack[i].after = stack[i+1].before
HistoryCoherent == /\ Chain(undo)
                   /\ \A i \in 1..(Len(redo)-1) : redo[i].before = redo[i+1].after
                   /\ (undo # <<>> => Top(undo).after = scene)
                   /\ (redo # <<>> => Top(redo).before = scene)
                   /\ Len(undo) + Len(redo) <= HistoryDepth
ClipIsolation ==
    /\ (Fork => \A c \in 1..2 : Visible(scene',c) = Visible(scene,c))
    /\ (RemoveLastPlacement => scene'.keys = scene.keys /\ Played(scene',1) = {} /\ scene'.base = scene.base)
    /\ \A at \in Frames : PasteColumn(at) =>
        /\ scene'.base = scene.base \cup {at}
        /\ Played(scene',1) = Played(scene,1) \cup {scene.placement[at + 1]}
    /\ \A at \in Frames, duration \in 1..2 : Ripple(at, duration) =>
        /\ scene'.keys = scene.keys
        /\ \A i \in DOMAIN scene.placement :
            scene'.placement[IF i <= at THEN i ELSE i + duration] = scene.placement[i]
        /\ \A i \in 1..duration : scene'.placement[at + i] = scene.placement[at + 1]
    /\ \A c \in 1..2, at \in Frames, put \in BOOLEAN :
        Edit({c},at,put) =>
            /\ scene'.base = scene.base
            /\ (scene.split => Visible(scene',3-c) = Visible(scene,3-c))
            /\ (~scene.split => Visible(scene',3-c) = Visible(scene',c))
ClipContract == [][ClipIsolation]_vars
GuardEdits ==
    /\ \A clips \in SUBSET {0,1,2}, at \in Frames, put \in BOOLEAN :
        Edit(clips, at, put) =>
            scene'.guards = (IF 0 \in clips THEN scene.guards \ {at} ELSE scene.guards)
    /\ \A at \in Frames, duration \in 1..2 :
        Ripple(at, duration) =>
            /\ at \notin scene'.guards
            /\ \A f \in scene.guards : (IF f >= at THEN f + duration ELSE f) \in scene'.guards
            /\ (at > 0 /\ at - 1 \notin scene.base => at - 1 \in scene'.guards)
            /\ (at \notin scene.base /\ at + duration \in Frames => at + duration \in scene'.guards)
    /\ (Stretch => scene'.materials = {2 * f : f \in scene.materials})
    /\ (Undo => scene' = Top(undo).before)
    /\ (Redo => scene' = Top(redo).after)
    /\ (Reopen => scene' = saved.expected /\ undo' = <<>> /\ redo' = <<>>)
GuardContract == [][GuardEdits]_vars
=========================================================================
