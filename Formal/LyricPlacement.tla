------------------------ MODULE LyricPlacement ------------------------
EXTENDS Naturals
VARIABLES layer, placement, plugin, visible, saved, removed, font, installed
VARIABLES depth, words, selected, confirming
content == <<layer, placement, plugin, visible, saved, removed, font, installed, depth, words, selected>>
vars == <<content, confirming>>
Modes == {"screen", "world", "bone", "camera", "plane", "foreground"}
Fonts == {"default", "custom"}
RenderedFont == IF installed THEN font ELSE "default"
Init == /\ layer = TRUE /\ placement = "screen" /\ plugin = TRUE
        /\ words = 0 /\ selected = "layer" /\ confirming = FALSE
        /\ font = "default" /\ installed \in BOOLEAN
        /\ visible = TRUE /\ saved = <<TRUE,"screen",font,1>> /\ removed = "none" /\ depth = 1
Place == /\ layer /\ plugin /\ placement = "screen" /\ placement' = "world"
         /\ UNCHANGED <<layer, plugin, visible, saved, removed>>
Bind == /\ layer /\ placement # "screen" /\ placement' \in Modes
        /\ UNCHANGED <<layer, plugin, visible, saved, removed>>
Delete == /\ layer /\ plugin /\ removed' = placement /\ layer' = FALSE
          /\ placement' = "screen" /\ UNCHANGED <<plugin, visible, saved>>
UndoDelete == /\ ~layer /\ plugin /\ removed # "none"
              /\ layer' = TRUE /\ placement' = removed /\ removed' = "none"
              /\ UNCHANGED <<plugin, visible, saved>>
ReleaseActor == /\ placement = "bone" \/ removed = "bone"
                /\ placement' = IF placement = "bone" THEN "world" ELSE placement
                /\ removed' = IF removed = "bone" THEN "world" ELSE removed
                /\ UNCHANGED <<layer, plugin, visible, saved>>
Save == /\ saved' = <<layer, placement, font, depth>>
        /\ UNCHANGED <<layer, placement, plugin, visible, removed>>
Reload == /\ layer' = saved[1] /\ placement' = saved[2] /\ removed' = "none"
          /\ font' = saved[3] /\ depth' = saved[4] /\ installed' \in BOOLEAN
          /\ UNCHANGED <<plugin, visible, saved>>
Toggle == /\ plugin' = ~plugin /\ removed' = "none"
          /\ UNCHANGED <<layer, placement, visible, saved>>
Seek == /\ visible' = ~visible /\ UNCHANGED <<layer, placement, plugin, saved, removed>>
Choose == /\ plugin /\ layer /\ font' \in Fonts /\ (font' = "custom" => installed)
          /\ UNCHANGED <<layer, placement, plugin, visible, saved, removed, installed>>
EditText == /\ plugin /\ layer /\ words' = 1 - words
            /\ selected' = IF placement # "screen" /\ selected = "placement" THEN "placement" ELSE "layer"
            /\ UNCHANGED <<layer, placement, plugin, visible, saved, removed, font, installed, depth>>
MoveZ == /\ placement \in {"plane", "foreground"}
         /\ \E value \in {0,1,3} : depth' = IF value = 0 THEN depth ELSE value
         /\ UNCHANGED <<layer, placement, plugin, visible, saved, removed, font, installed>>
Change == ((Place \/ Bind \/ UndoDelete \/ ReleaseActor \/ Save \/ Toggle \/ Seek) /\ UNCHANGED <<font, installed, depth>>)
          \/ Reload \/ (Choose /\ UNCHANGED depth) \/ MoveZ
Next == \/ /\ layer /\ plugin /\ words = 1 /\ confirming' = ~confirming /\ UNCHANGED content
        \/ /\ Delete /\ (words = 0 \/ confirming) /\ confirming' = FALSE
           /\ selected' = "layer" /\ UNCHANGED <<words, font, installed, depth>>
        \/ /\ ~confirming /\ EditText /\ UNCHANGED confirming
        \/ /\ ~confirming /\ Change /\ UNCHANGED <<words, confirming>>
           /\ selected' = IF placement' = "screen" THEN "layer" ELSE IF Place \/ Bind THEN "placement" ELSE selected
Spec == Init /\ [][Next]_vars
Valid == /\ placement \in Modes /\ (~layer => placement = "screen")
         /\ depth > 0 /\ saved[4] > 0
         /\ (removed \in Modes => ~layer /\ plugin)
         /\ (confirming => layer /\ plugin /\ words = 1)
Overlay == plugin /\ layer /\ visible /\ placement = "screen"
Scene == plugin /\ visible /\ placement \in {"camera","bone","world","plane"} /\ depth < 2
Front == plugin /\ visible /\ placement = "foreground"
SingleDisplay == /\ ~(Overlay /\ Scene) /\ ~(Scene /\ Front) /\ ~(Front /\ Overlay)
                 /\ ((Overlay \/ Scene \/ Front) <=> (plugin /\ layer /\ visible /\
                     (depth = 1 \/ placement \in {"screen","foreground"})))
RestoreBinding == [][(Reload => <<layer', placement', font', depth'>> = saved) /\
                      (Save => saved'[3] = font) /\
                      (~installed' => RenderedFont' = "default") /\
                      (installed' => RenderedFont' = font') /\
                      (UndoDelete => placement' = removed) /\
                      (Delete /\ words = 1 => confirming) /\
                      (confirming /\ layer' => UNCHANGED content) /\
                      (ReleaseActor => placement' # "bone" /\ removed' # "bone") /\
                      (EditText => placement' = placement /\ selected' = selected) /\
                      (Toggle => UNCHANGED placement)]_vars
======================================================================
