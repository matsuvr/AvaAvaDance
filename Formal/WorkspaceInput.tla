--------------------------- MODULE WorkspaceInput ---------------------------
VARIABLES dialog, operation, enabled, menu, field, playing, held, local, conflict, target, tool
VARIABLES working, editing, channel, filter, selected
workspace == <<dialog, operation, enabled>>
keyboard == <<menu, field, playing, held>>
preferences == <<local, conflict>>
viewport == <<target, tool, working, editing, channel>>
timeline == <<filter, selected>>
vars == <<workspace, keyboard, preferences, viewport, timeline>>
Rows == {"base", "layer", "expression", "finish"}
Visible == IF filter = "expression" THEN {"expression"} ELSE Rows
Numeric == {"propBase", "propLayer", "bone", "shot"}

Init == /\ dialog = FALSE /\ operation = FALSE /\ enabled = TRUE
        /\ menu = FALSE /\ field = FALSE /\ playing = FALSE /\ held = FALSE
        /\ local = "inherit" /\ conflict = FALSE
        /\ target = "bone" /\ tool = "select"
        /\ working = FALSE /\ editing = "none" /\ channel = "all"
        /\ filter \in {"off", "all"} /\ selected = {}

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

Input ==
        \/ /\ OpenDialog \/ CloseDialog \/ BeginOperation \/ EndOperation
           /\ UNCHANGED <<keyboard, local>> /\ conflict' = IF dialog' THEN conflict ELSE FALSE
        \/ /\ menu' = ~menu /\ UNCHANGED <<workspace, field, playing, held, preferences>>
        \/ /\ field' = ~field /\ UNCHANGED <<workspace, menu, playing, held, preferences>>
        \/ \E area \in {"timeline", "view"}, key \in {"Alt+V", "Ctrl+F8"} : Press(area, key)
        \/ Release \/ Escape \/ Edit
ChangeTarget ==
    /\ target' \in Numeric \cup {"light", "expression", "none"}
    /\ tool' = IF target' # "propBase" /\ tool = "scale" THEN "select" ELSE tool
    /\ channel' = IF target' = target THEN channel ELSE "all"
    /\ editing' = "none"
    /\ UNCHANGED working
ViewPreset ==
    /\ working' = TRUE /\ editing' = "none"
    /\ UNCHANGED <<target, tool, channel>>
DragAxis ==
    /\ editing' = IF target \in Numeric /\ (target # "shot" \/ ~working) THEN target ELSE "none"
    /\ UNCHANGED <<target, tool, working, channel>>
FocusAxis(axis) ==
    /\ target \in Numeric /\ channel' = axis
    /\ UNCHANGED <<target, tool, working, editing>>
ChooseTool ==
    /\ enabled /\ ~menu /\ ~field /\ ~held
    /\ UNCHANGED <<workspace, keyboard, preferences>>
    /\ \/ ChangeTarget \/ ViewPreset \/ DragAxis
       \/ \E axis \in {"x", "y"} : FocusAxis(axis)
       \/ /\ working' = FALSE /\ editing' = "none" /\ UNCHANGED <<target, tool, channel>>
       \/ /\ UNCHANGED <<target, working, editing, channel>>
          /\ tool' \in {"select", "move", "rotate", "scale"}
          /\ (tool' = "scale" => target = "propBase")
SelectGroup(layer) ==
    /\ filter = "all" /\ UNCHANGED filter
    /\ selected' = IF layer THEN {"layer"} ELSE {"base"}
TimelineInput ==
    \/ /\ filter' \in {"all", "expression"} /\ selected' = selected \cap Visible'
    \/ /\ UNCHANGED filter /\ selected' = Visible
    \/ SelectGroup(TRUE) \/ SelectGroup(FALSE)
Next == \/ /\ filter = "off" /\ UNCHANGED timeline
           /\ (Input /\ UNCHANGED viewport) \/ ChooseTool
        \/ /\ filter # "off" /\ UNCHANGED <<workspace, keyboard, preferences, viewport>>
           /\ TimelineInput
ScaleTarget == tool = "scale" => target = "propBase"
TargetSafety ==
    /\ editing \in {"none", target}
    /\ (target \notin Numeric => editing = "none" /\ channel = "all")
    /\ (working => editing # "shot")
    /\ selected \subseteq Visible
SelectionContract == [][
    /\ (ViewPreset => UNCHANGED target)
    /\ (\A axis \in {"x", "y"} : FocusAxis(axis) => channel' = axis)
    /\ (SelectGroup(FALSE) => selected' = {"base"})
    /\ (SelectGroup(TRUE) => selected' = {"layer"})
]_vars
Spec == Init /\ [][Next]_vars
WorkspaceAvailable == enabled = (~dialog /\ ~operation)
ScopedKey == /\ PlayKey("view") = "Alt+V"
             /\ (local = "clear" => PlayKey("timeline") = "none")
             /\ (local = "replace" => PlayKey("timeline") = "Ctrl+F8")
InputPriority == [][((dialog \/ operation \/ menu \/ field) => UNCHANGED playing)
                     /\ ((dialog \/ operation \/ menu \/ field \/ held) => UNCHANGED viewport)
                     /\ (held /\ ~playing => ~playing')
                     /\ (local # "replace" /\ local' = "replace" => conflict)]_vars
=============================================================================
