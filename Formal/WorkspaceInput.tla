--------------------------- MODULE WorkspaceInput ---------------------------
VARIABLES dialog, operation, enabled, menu, field, playing, held, local, conflict
workspace == <<dialog, operation, enabled>>
keyboard == <<menu, field, playing, held>>
preferences == <<local, conflict>>
vars == <<workspace, keyboard, preferences>>

Init == /\ dialog = FALSE /\ operation = FALSE /\ enabled = TRUE
        /\ menu = FALSE /\ field = FALSE /\ playing = FALSE /\ held = FALSE
        /\ local = "inherit" /\ conflict = FALSE

OpenDialog == /\ ~dialog /\ dialog' = TRUE /\ enabled' = FALSE /\ UNCHANGED operation
CloseDialog == /\ dialog /\ dialog' = FALSE /\ enabled' = ~operation /\ UNCHANGED operation
BeginOperation == /\ ~operation /\ operation' = TRUE /\ enabled' = FALSE /\ UNCHANGED dialog
EndOperation == /\ operation /\ operation' = FALSE /\ enabled' = ~dialog /\ UNCHANGED dialog

PlayKey(area) == IF area = "timeline" THEN
                    CASE local = "inherit" -> "Alt+V"
                      [] local = "clear" -> "none"
                      [] OTHER -> "Ctrl+F8"
                 ELSE "Alt+V"

Press(area, key) ==
    /\ held' = TRUE
    /\ playing' = IF enabled /\ ~field /\ ~menu /\ ~held /\ key = PlayKey(area)
                      THEN ~playing ELSE playing
    /\ UNCHANGED <<workspace, menu, field, preferences>>
Release == /\ held' = FALSE /\ UNCHANGED <<workspace, menu, field, playing, preferences>>
Escape ==
    /\ enabled /\ ~field
    /\ menu' = FALSE
    /\ playing' = IF menu THEN playing ELSE FALSE
    /\ UNCHANGED <<workspace, field, held, preferences>>

Edit ==
    /\ dialog
    /\ UNCHANGED <<workspace, keyboard>>
    /\ \/ /\ conflict' = TRUE /\ UNCHANGED local
       \/ /\ conflict /\ local' = "replace" /\ conflict' = FALSE
       \/ /\ local' \in {"inherit", "clear"} /\ conflict' = FALSE

Next == \/ /\ OpenDialog \/ CloseDialog \/ BeginOperation \/ EndOperation
           /\ UNCHANGED <<keyboard, local>> /\ conflict' = IF dialog' THEN conflict ELSE FALSE
        \/ /\ menu' = ~menu /\ UNCHANGED <<workspace, field, playing, held, preferences>>
        \/ /\ field' = ~field /\ UNCHANGED <<workspace, menu, playing, held, preferences>>
        \/ \E area \in {"timeline", "view"}, key \in {"Alt+V", "Ctrl+F8"} : Press(area, key)
        \/ Release \/ Escape \/ Edit
Spec == Init /\ [][Next]_vars
WorkspaceAvailable == enabled = (~dialog /\ ~operation)
ScopedKey == /\ PlayKey("view") = "Alt+V"
             /\ (local = "clear" => PlayKey("timeline") = "none")
             /\ (local = "replace" => PlayKey("timeline") = "Ctrl+F8")
InputPriority == [][((dialog \/ operation \/ menu \/ field) => UNCHANGED playing)
                     /\ (held /\ ~playing => ~playing')
                     /\ (local # "replace" /\ local' = "replace" => conflict)]_vars
=============================================================================
