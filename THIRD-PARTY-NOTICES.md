# Third-party notices

Rhea Companion uses code from VisitAPI. Its source repository also holds a copy of BigBrain, to build against.

## VisitAPI

https://github.com/TricolourSky/VisitAPI, by TricolourSky.

Rhea standing in the hideout (`Client/World/HideoutRhea.cs`) is adapted from its `Client/HideoutCast.cs` and
`Client/TriggerQuest.cs`: loading a character with the game's own model loader, posing it like the hideout's
mannequins, and the "press F" point on it. How she moves there (`Client/World/HideoutPose.cs`: breathing, shifting her
weight, looking at the player) is adapted from its `Client/PoseRig.cs` and `Client/HideoutStroll.cs`.

```
MIT License

Copyright (c) 2026 TricolourSky

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## BigBrain

https://github.com/DrakiaXYZ/SPT-BigBrain, by DrakiaXYZ.

Rhea following you in a raid (`Client/Raid/Follow.cs`) runs on it. `Client/Libs/DrakiaXYZ-BigBrain.dll` is an unchanged
copy of its 2.0.0 release, there only so the client can be built without a game install, with its licence (MIT) beside it
in `Client/Libs/DrakiaXYZ-BigBrain-LICENSE.txt`. It is not part of the mod's download: players install BigBrain themselves.
