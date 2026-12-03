-------------------------- MODULE EditorHistory --------------------------
EXTENDS Naturals, Sequences
CONSTANT HistoryDepth
VARIABLES scene, undo, redo
vars == <<scene, undo, redo>>
Frames == 0..2
Empty == [split |-> FALSE, base |-> {0}, keys |-> <<{}, {}>>]
Source(s, clip) == IF clip = 0 \/ s.split THEN clip ELSE 1
Visible(s, clip) == s.keys[Source(s, clip)]
Top(stack) == stack[Len(stack)]
Pop(stack) == SubSeq(stack, 1, Len(stack) - 1)
Init == /\ scene = Empty /\ undo = <<>> /\ redo = <<>>

Commit(next) == /\ next # scene /\ Len(undo) < HistoryDepth
                /\ scene' = next /\ redo' = <<>>
                /\ undo' = Append(undo, [before |-> scene, after |-> next])
Edit(clips, at, put) ==
    LET touched == {Source(scene, c) : c \in clips}
        keys == [i \in 1..2 |-> IF i \notin touched THEN scene.keys[i]
                 ELSE IF put THEN scene.keys[i] \cup {at} ELSE scene.keys[i] \ {at}]
        base == IF 0 \notin touched THEN scene.base ELSE IF put THEN scene.base \cup {at}
                ELSE IF at = 0 THEN scene.base ELSE scene.base \ {at}
    IN Commit([scene EXCEPT !.keys = keys, !.base = base])
Fork == /\ ~scene.split
        /\ Commit([scene EXCEPT !.split = TRUE, !.keys[2] = scene.keys[1]])
Undo == /\ undo # <<>> /\ scene' = Top(undo).before
        /\ redo' = Append(redo, Top(undo)) /\ undo' = Pop(undo)
Redo == /\ redo # <<>> /\ scene' = Top(redo).after
        /\ undo' = Append(undo, Top(redo)) /\ redo' = Pop(redo)
ReplaceDocument == /\ scene' = Empty /\ undo' = <<>> /\ redo' = <<>>
Next == \/ \E clips \in SUBSET {0,1,2}, at \in Frames, put \in BOOLEAN : Edit(clips, at, put)
        \/ Fork \/ Undo \/ Redo \/ ReplaceDocument
Spec == Init /\ [][Next]_vars
WellFormed == /\ scene.split \in BOOLEAN /\ scene.keys \in [1..2 -> SUBSET Frames]
              /\ 0 \in scene.base /\ scene.base \subseteq Frames /\ (~scene.split => scene.keys[2] = {})
Chain(stack) == \A i \in 1..(Len(stack)-1) : stack[i].after = stack[i+1].before
HistoryCoherent == /\ Chain(undo)
                   /\ \A i \in 1..(Len(redo)-1) : redo[i].before = redo[i+1].after
                   /\ (undo # <<>> => Top(undo).after = scene)
                   /\ (redo # <<>> => Top(redo).before = scene)
                   /\ Len(undo) + Len(redo) <= HistoryDepth
ClipIsolation ==
    /\ (Fork => \A c \in 1..2 : Visible(scene',c) = Visible(scene,c))
    /\ \A c \in 1..2, at \in Frames, put \in BOOLEAN :
        Edit({c},at,put) =>
            /\ (scene.split => Visible(scene',3-c) = Visible(scene,3-c))
            /\ (~scene.split => Visible(scene',3-c) = Visible(scene',c))
ClipContract == [][ClipIsolation]_vars
=========================================================================
