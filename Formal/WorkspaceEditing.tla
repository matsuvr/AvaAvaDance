------------------------ MODULE WorkspaceEditing ------------------------
EXTENDS Naturals, FiniteSets

Channels == 1..2
Joint == 1
IkDisabled == 2
Pose == [Channels -> BOOLEAN]
Destinations == {"base", "clip"}
Frames == 0..1
Empty == [axis \in Channels |-> FALSE]
Start == [at \in Frames |-> [target \in Destinations |-> Empty]]
NoGesture == [frame |-> 2, target |-> "base", auto |-> FALSE, before |-> Empty, stale |-> FALSE]
NoHistory == [frame |-> 2, target |-> "base", undone |-> FALSE,
              before |-> Start, after |-> Start, oldDraft |-> Empty, newDraft |-> Empty]

VARIABLES frame, destination, auto, writable, gesture, saved, draft, history
vars == <<frame, destination, auto, writable, gesture, saved, draft, history>>
CurrentKey == saved[frame][destination]
Init ==
    /\ frame = 0 /\ destination = "base" /\ auto = FALSE /\ writable = TRUE
    /\ gesture = NoGesture /\ saved = Start /\ draft = Empty /\ history = NoHistory

Begin ==
    /\ gesture = NoGesture
    /\ gesture' = [frame |-> frame, target |-> destination, auto |-> auto, before |-> draft, stale |-> FALSE]
    /\ UNCHANGED <<frame, destination, auto, writable, saved, draft, history>>

Edit(axis) ==
    /\ gesture # NoGesture
    /\ draft' = [draft EXCEPT ![axis] = ~@]
    /\ UNCHANGED <<frame, destination, auto, writable, gesture, saved, history>>

EditLimb ==
    /\ gesture # NoGesture /\ ~gesture.stale /\ writable
    /\ draft' = [draft EXCEPT ![Joint] = ~@, ![IkDisabled] = TRUE]
    /\ UNCHANGED <<frame, destination, auto, writable, gesture, saved, history>>

ChangeContext(at, target) ==
    /\ <<at, target>> # <<frame, destination>>
    /\ frame' = at /\ destination' = target /\ draft' = saved[at][target]
    /\ gesture' = NoGesture
    /\ UNCHANGED <<auto, writable, saved, history>>

Toggle ==
    /\ auto' = ~auto
    /\ UNCHANGED <<frame, destination, writable, gesture, saved, draft, history>>

SetWritable ==
    /\ writable' = ~writable
    /\ UNCHANGED <<frame, destination, auto, saved, history, gesture, draft>>

RevisionChanged ==
    /\ gesture.auto /\ gesture' = [gesture EXCEPT !.stale = TRUE]
    /\ UNCHANGED <<frame, destination, auto, writable, saved, draft, history>>

Commit(next, beforeDraft, afterDraft) ==
    /\ saved' = next /\ draft' = afterDraft
    /\ history' = [frame |-> frame, target |-> destination, undone |-> FALSE,
                  before |-> saved, after |-> next, oldDraft |-> beforeDraft, newDraft |-> afterDraft]

Finish(solvable) ==
    /\ gesture # NoGesture
    /\ gesture' = NoGesture
    /\ UNCHANGED <<frame, destination, auto, writable>>
    /\ IF gesture.before = draft \/ gesture.stale
       THEN UNCHANGED <<saved, draft, history>>
       ELSE IF gesture.auto /\ writable /\ solvable
            THEN Commit([saved EXCEPT ![frame][destination] = draft], gesture.before, draft)
            ELSE Commit(saved, gesture.before, draft)

RegisterChannels(axes, solvable) ==
    /\ gesture = NoGesture /\ writable
    /\ IF solvable
       THEN LET key == [axis \in Channels |-> IF axis \in axes THEN draft[axis] ELSE CurrentKey[axis]]
            IN Commit([saved EXCEPT ![frame][destination] = key], draft, draft)
       ELSE UNCHANGED <<saved, draft, history>>
    /\ UNCHANGED <<frame, destination, auto, writable, gesture>>

Replay(forward) ==
    /\ gesture = NoGesture /\ history # NoHistory /\ history.undone = forward
    /\ history' = [history EXCEPT !.undone = ~forward]
    /\ frame' = history.frame /\ destination' = history.target
    /\ saved' = IF forward THEN history.after ELSE history.before
    /\ draft' = IF forward THEN history.newDraft ELSE history.oldDraft
    /\ UNCHANGED <<auto, writable, gesture>>

ReplaceDocument ==
    /\ saved' = Start /\ draft' = Empty /\ history' = NoHistory /\ gesture' = NoGesture
    /\ frame' = 0 /\ destination' = "base" /\ writable' = TRUE /\ UNCHANGED auto

Next ==
    \/ Begin \/ EditLimb \/ \E a \in Channels : Edit(a)
    \/ \E at \in Frames, target \in Destinations : ChangeContext(at, target)
    \/ Toggle \/ SetWritable \/ RevisionChanged \/ \E ok \in BOOLEAN : Finish(ok)
    \/ \E axes \in (SUBSET Channels) \ {{}}, ok \in BOOLEAN : RegisterChannels(axes, ok)
    \/ \E forward \in BOOLEAN : Replay(forward) \/ ReplaceDocument

Spec == Init /\ [][Next]_vars
KeyBudget ==
    Cardinality({slot \in Frames \X Destinations : saved[slot[1]][slot[2]] # Empty}) <= 1

WellFormed ==
    /\ saved \in [Frames -> [Destinations -> Pose]] /\ draft \in Pose
    /\ history.oldDraft \in Pose /\ history.newDraft \in Pose
    /\ gesture # NoGesture => <<gesture.frame, gesture.target>> = <<frame, destination>>
    /\ history # NoHistory => saved = (IF history.undone THEN history.before ELSE history.after)

OnlyCurrentKey ==
    \A at \in Frames, target \in Destinations :
        <<at, target>> # <<frame, destination>> => saved'[at][target] = saved[at][target]

Editing ==
    /\ \A ok \in BOOLEAN : Finish(ok) =>
          /\ OnlyCurrentKey
          /\ ((gesture.before # draft /\ ~gesture.stale /\ gesture.auto /\ writable /\ ok) => saved'[frame][destination] = draft)
          /\ ((~gesture.auto \/ ~writable \/ ~ok) => saved' = saved)
    /\ \A axes \in (SUBSET Channels) \ {{}} :
          /\ RegisterChannels(axes, FALSE) => UNCHANGED <<saved, draft, history>>
          /\ RegisterChannels(axes, TRUE) =>
                /\ OnlyCurrentKey
                /\ history'.oldDraft = draft /\ history'.newDraft = draft
                /\ \A a \in Channels :
                       /\ saved'[frame][destination][a] = (IF a \in axes THEN draft[a] ELSE CurrentKey[a])
                       /\ draft'[a] = draft[a]
    /\ (gesture.stale /\ gesture' = NoGesture /\ ~ReplaceDocument => UNCHANGED <<saved, history>>)
    /\ (EditLimb => /\ UNCHANGED <<saved, history>>
                       /\ draft'[Joint] # draft[Joint] /\ draft'[IkDisabled])
    /\ (Begin \/ (\E at \in Frames, target \in Destinations : ChangeContext(at, target)) \/
        (\E a \in Channels : Edit(a))) => saved' = saved

KeyContract == [][Editing]_vars
UndoContract == [][\A forward \in BOOLEAN : Replay(forward) =>
    draft' = (IF forward THEN history.newDraft ELSE history.oldDraft)]_vars
=========================================================================
