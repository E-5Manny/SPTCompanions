#!/usr/bin/env python3
"""Prints a game UI object's hierarchy straight from the game's asset files (needs `pip install UnityPy`).

    python3 tools/dump_ui.py <game>/EscapeFromTarkov_Data/level44 MenuScreen
    python3 tools/dump_ui.py <game>/EscapeFromTarkov_Data/level49 TaskBar 5
    python3 tools/dump_ui.py <game>/EscapeFromTarkov_Data/level49 --script MenuTaskBar

Each line shows name, anchored position, size, anchors, pivot and the components (script names for
MonoBehaviours), which is what you need to know before cloning or moving a game UI element: is it
positioned by hand or by a layout group, and what is it nested in? The last argument is the depth.
With --script, lists the objects carrying that component instead, to find which file a screen is in
(`grep -l -a <ObjectName> level* *.assets` narrows the candidates first).
"""
import sys

import UnityPy


def script_name(obj):
    try:
        return obj.read(check_read=False).m_Script.read().m_ClassName
    except Exception:
        return "?"


def describe(game_object, depth, max_depth):
    components, rect = [], None
    for entry in game_object.m_Component:
        pointer = entry.component if hasattr(entry, "component") else entry
        try:
            obj = pointer.deref()
        except Exception:
            continue
        kind = obj.type.name
        if kind == "RectTransform":
            rect = obj.read()
        elif kind == "MonoBehaviour":
            components.append(script_name(obj))
        elif kind not in ("CanvasRenderer", "Transform"):
            components.append(kind)

    geometry = ""
    if rect is not None:
        pos, size, lo, hi, pivot = rect.m_AnchoredPosition, rect.m_SizeDelta, rect.m_AnchorMin, rect.m_AnchorMax, rect.m_Pivot
        geometry = (f" pos=({pos.x:.0f},{pos.y:.0f}) size=({size.x:.0f},{size.y:.0f})"
                    f" anchors=({lo.x:g},{lo.y:g})-({hi.x:g},{hi.y:g}) pivot=({pivot.x:g},{pivot.y:g})")
    state = "" if game_object.m_IsActive else " [inactive]"
    print(f"{'  ' * depth}{game_object.m_Name}{state}{geometry}  <{', '.join(components)}>")

    if rect is not None and depth < max_depth:
        for child in rect.m_Children:
            try:
                describe(child.read().m_GameObject.read(), depth + 1, max_depth)
            except Exception:
                continue


def main():
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    env = UnityPy.load(sys.argv[1])

    if sys.argv[2] == "--script":
        for obj in env.objects:
            if obj.type.name == "MonoBehaviour" and script_name(obj) == sys.argv[3]:
                print(f"{sys.argv[3]} is on: {obj.read(check_read=False).m_GameObject.read().m_Name}")
        return

    name, max_depth = sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 4
    found = 0
    for obj in env.objects:
        if obj.type.name == "GameObject":
            game_object = obj.read()
            if game_object.m_Name == name:
                found += 1
                describe(game_object, 0, max_depth)
    if not found:
        print(f"No object named {name!r} in {sys.argv[1]}")


if __name__ == "__main__":
    main()
