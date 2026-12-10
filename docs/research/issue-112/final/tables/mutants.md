# Mutants (#112)

`tools/mutate.py` ran 60 hand-chosen mutants. The tests kill 54. One showed code without an effect, which is gone. Five stay: four are equivalent, and one is a judgment call. R03, R05, R08, R11, V01, T01, T02 and X03 survived the first run, and each got a new test. O03 to O09 and R12 came with the fixes of the review. They replace O01 and O02, whose code is gone.

| Mutant | File | Change | Result | First test that kills it, or the reason |
|---|---|---|---|---|
| O03 | `environment_box.glsl:20` | the margin ignores the distance from the eye | killed | `EnvironmentBoxRenderTests.TheTopOfAHullReflectsWhatStandsBeyondTheHullAndNeverItself` |
| O04 | `environment_box.glsl:20` | a margin of 1% of the distance | killed | `EnvironmentBoxShaderTests.ASurfaceInsideAFaceByMoreThanRoundingReadsTheFace` |
| O05 | `environment_box.glsl:21` | the margin ignores the box's own rounding | killed | `EnvironmentBoxShaderTests.AReflectionThatLeavesTheBoxFromAFaceKeepsItsDirectionWhereRoundingPutsTheSurfaceJustInside` |
| O06 | `environment_box.glsl:21` | a margin of 1/10,000 of the box's scale | killed | `EnvironmentBoxShaderTests.ASurfaceInsideAFaceByMoreThanRoundingReadsTheFace` |
| O07 | `environment_box.glsl:41` | every position above the low faces counts as on them | killed | `EnvironmentBoxRenderTests.ARoughFloorPlacesTheCapturedOpeningByItsFittedBox` |
| O08 | `environment_box.glsl:41` | no margin at the low faces | killed | `EnvironmentBoxShaderTests.ASurfaceOnAFaceOfTheBoxThatRoundingPutsJustOutsideReadsTheFarSide` |
| O09 | `environment_box.glsl:42` | no margin at the high faces | killed | `EnvironmentBoxRenderTests.TheTopOfAHullReflectsWhatStandsBeyondTheHullAndNeverItself` |
| R12 | `volume_receive.glsl:215` | the fade takes the square of the weight that no grid reads | killed | `LightVolumeLocalReflectionTests.ARoughSurfaceInTheOpenReflectsTheWholeMapAllThroughTheFadeOfTheVolume` |
| S01 | `SceneBatcher.cs:618` | the box ignores the map's axes | killed | `EnvironmentBoxTests.AWallThatTurnsWithItsFrameKeepsItsEnclosureInTheFramesAxes` |
| S02 | `SceneBatcher.cs:618` | the box ignores the instance's turn | killed | `EnvironmentBoxTests.AWallThatTurnsWithItsFrameKeepsItsEnclosureInTheFramesAxes` |
| S03 | `SceneBatcher.cs:619` | the middle is not scaled | killed | `EnvironmentBoxTests.ATurnedMirroredAndStretchedWallIsEnclosedByItsCorners` |
| S04 | `SceneBatcher.cs:620` | the half size is not scaled | killed | `EnvironmentBoxTests.ATurnedMirroredAndStretchedWallIsEnclosedByItsCorners` |
| S05 | `SceneBatcher.cs:625` | the sphere does not cut the low side | killed | `EnvironmentBoxTests.ABallThatSpinsKeepsItsEnclosure` |
| S06 | `SceneBatcher.cs:626` | the sphere does not cut the high side | killed | `EnvironmentBoxTests.ABallThatSpinsKeepsItsEnclosure` |
| S07 | `SceneBatcher.cs:622` | the reach along x can be negative | killed | `EnvironmentBoxTests.ATurnedMirroredAndStretchedWallIsEnclosedByItsCorners` |
| S08 | `SceneBatcher.cs:616` | the sphere alone bounds a mesh | killed | `EnvironmentBoxTests.AWallThatTurnsWithItsFrameKeepsItsEnclosureInTheFramesAxes` |
| S09 | `PreparedScene.cs:768` | a deformed copy keeps the box of its rest pose | killed | `BatcherDeformTests.TheMapBoxContainsEveryTransformedOffScreenDeformedVertexDespiteASmallCullingRadius` |
| K01 | `MeshClusters.cs:47` | the box of the first cluster alone | killed | `GeometryStoreUploadTests.AnUploadedMeshsBoxHoldsAllOfItsClusters` |
| K02 | `GeometryStore.cs:266` | an uploaded mesh has no box | killed | `GeometryStoreUploadTests.AnUploadedMeshsBoxHoldsAllOfItsClusters` |
| H01 | `PrefilterLevels.cs:97` | a small map's mirror level eases | killed | `PrefilterLevelsTests.TheFirstEasedLevelIsTheSharpestThatASurfaceWithoutAWholeReflectionRayReads` |
| H02 | `PrefilterLevels.cs:97` | no tolerance for rounding | removed | Removed. The tolerance did nothing: 0.4f lies above 0.4, so a product that should be whole never rounds below it. The code now is this mutant. |
| H03 | `PrefilterLevels.cs:90` | the eased levels start too late | killed | `PrefilterLevelsTests.TheTargetsHoldEveryEasedTexelOfEveryMapAfterTheEndDrawOfEachFace` |
| R01 | `volume_receive.glsl:128` | the local light also brightens the reflection | killed | `LightVolumeLocalReflectionTests.ARoughSurfaceInABrightRoomReflectsNoMoreThanTheEnvironment` |
| R02 | `volume_receive.glsl:128` | the reflection is never darkened | killed | `LightVolumeLocalReflectionTests.ARoughSurfaceInAClosedDarkRoomReflectsNoSky` |
| R03 | `volume_receive.glsl:156` | no darkening in the hand-over band | killed | `LightVolumeLocalReflectionTests.ASurfaceWhereTheRaysHandOverToTheMapReflectsNoSkyInAClosedDarkRoom` |
| R04 | `volume_receive.glsl:151` | the light around the normal, not the reflection | killed | `LightVolumeLocalReflectionTests.ARoughSurfaceInADimRoomReflectsTheEnvironmentByTheShareOfItsLightThatReachesTheSurface` |
| R05 | `volume_receive.glsl:208` | the blind weight stays in the transmission around the reflection | killed | `LightVolumeLocalReflectionTests.ASurfaceThatNoGridSeesReflectsNoSky` |
| R06 | `volume_receive.glsl:215` | the map shares of the two borders swapped | killed | `LightVolumeLocalReflectionTests.ABrightThingThatTheEyeSeesButTheSurfaceDoesNotAddsLittleToItsReflection` |
| R07 | `volume_receive.glsl:216` | the near light does not count | killed | `LightVolumeLocalReflectionTests.ABrightThingThatTheEyeSeesButTheSurfaceDoesNotAddsLittleToItsReflection` |
| R08 | `volume_receive.glsl:195` | the handed-down weight reads no light around the reflection | killed | `LightVolumeLocalReflectionTests.ASurfaceThatTheFinestGridDoesNotSeeTakesTheShareThatTheNextGridSees` |
| R09 | `volume_receive.glsl:227` | sharp and broad parts swapped | killed | `LightVolumeMapFadeTests.TheSharpReflectionsInAClosedHallStayClosedThroughTheGridsWholeReach` |
| R10 | `volume_receive.glsl:216` | the map always counts whole | killed | `LightVolumeLocalReflectionTests.ARoughSurfaceInAClosedDarkRoomReflectsNoSky` |
| R11 | `volume_receive.glsl:227` | the sharp part takes the factor too | killed | `LightVolumeLocalReflectionTests.TheSharpPartThatNoRayGivesTakesItsOwnOpennessAndNotTheBroadPartsShareToo` |
| V01 | `volume.glsl:1502` | red in place of the luminance | killed | `LightVolumeLocalReflectionTests.ASurfaceThatTheFinestGridDoesNotSeeTakesTheShareThatTheNextGridSees` |
| V02 | `volume.glsl:1514` | the light around the reflection is not normalized | killed | `LightVolumeLocalReflectionTests.ARoughSurfaceInADimRoomReflectsTheEnvironmentByTheShareOfItsLightThatReachesTheSurface` |
| T01 | `temporal.glsl:123` | no box in the comparison light | killed | `LightVolumeLocalReflectionTests.AReflectionIsComparedWithTheMapsLightTowardThePlaceThatItMeets` |
| T02 | `temporal.glsl:124` | the hemisphere's light of the normal | killed | `LightVolumeLocalReflectionTests.TheHemispheresLightAroundAReflectionIsItsReflection` |
| F01 | `volume_filter.comp:45` | the glossy lobes are as wide as the diffuse | killed | `FarBorderTests.AGlossyLobeHoldsTheTransmissionAroundItsAxisByTheCosineToTheFourthPower` |
| F02 | `volume_filter.comp:52` | the glossy transmission takes the diffuse weight | killed | `FarBorderTests.AGlossyLobeHoldsTheTransmissionAroundItsAxisByTheCosineToTheFourthPower` |
| F03 | `volume_filter.comp:46` | the glossy lobes are always open | killed | `FarBorderTests.AGlossyLobeHoldsTheTransmissionAroundItsAxisByTheCosineToTheFourthPower` |
| N01 | `volume_snap_blend.comp:44` | the glossy transmission does not blend | killed | `LightVolumeSnapBlendTests.ASecondSnapDuringABlendStartsFromTheLobesShownAtThatMoment` |
| N02 | `volume_snap_blend.comp:34` | the glossy history is not stored | killed | `LightVolumeSnapBlendTests.ASecondSnapDuringABlendStartsFromTheLobesShownAtThatMoment` |
| N03 | `volume_snap_blend.comp:44` | the glossy history at the old place | killed | `LightVolumeSnapBlendTests.ASecondSnapDuringABlendStartsFromTheLobesShownAtThatMoment` |
| B01 | `volume_border.comp:140` | the far light on the positive side alone | killed | `FarBorderTests.InOpenSpaceEachDirectionsFarLobeTakesTheStarsCosineIntegralOverItsCone` |
| B02 | `volume_border.comp:122` | the faces share one part | killed | `FarBorderEaseTests.ARefreshOfEveryFaceShowsTheNewFarLightAtOnce` |
| P01 | `environment_prefilter.comp:196` | the first eased level takes a capture at once | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces` |
| P02 | `environment_prefilter.comp:205` | every move takes one draw | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces` |
| P03 | `environment_prefilter.comp:204` | no texel sets the end of the move | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces` |
| X01 | `environment_specular_targets.glsl:24` | the levels overlap in the buffer | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces` |
| X02 | `environment_specular_targets.glsl:25` | the maps share one block | killed | `EnvironmentSpecularEaseTests.AWholeMapCapturedOnItsTurnMovesWhileAnotherMapDraws` |
| X03 | `environment_specular_targets.glsl:23` | a map overlaps the one before | killed | `EnvironmentSpecularEaseTests.AWholeMapCapturedOnItsTurnMovesWhileAnotherMapDraws` |
| E01 | `environment_specular_ease.comp:52` | the last draw of a move is skipped | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces` |
| E02 | `environment_specular_ease.comp:57` | the sharp levels ease from a wrong place | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceShowsInTheSharpLevelsAtOnce` |
| E03 | `environment_specular_ease.comp:56` | every binding takes the first level's size | killed | `EnvironmentSpecularEaseTests.ARedrawnFaceMovesTheRoughLevelsInEqualStepsOverOneTurnOfTheFaces` |
| E04 | `environment_specular_ease.comp:51` | a finished face is written again | survived | Equivalent. A face past its move already shows its target, and the ease gives the target again. The return saves the writes. |
| Q01 | `EnvironmentPrefilterPass.cs:252` | a whole capture discards the light that it eases from | survived | Judgment call. Vulkan may discard the old light here, but the driver of aleph (RADV) keeps it, so no test on this machine can see it. |
| Q02 | `EnvironmentPrefilterPass.cs:69` | no ease on a draw without a captured face | survived | Equivalent. `EnvironmentFaces.InTurn` gives every draw at least one face, so no draw lacks a captured face. |
| Q03 | `EnvironmentPrefilterPass.cs:329` | only the first map eases | killed | `EnvironmentSpecularEaseTests.AWholeMapCapturedOnItsTurnMovesWhileAnotherMapDraws` |
| Q04 | `EnvironmentPrefilterPass.cs:328` | the dispatch covers the sharp levels too | survived | Equivalent. The shader skips every texel outside an eased level. The smaller dispatch saves time. |
| Q05 | `EnvironmentPrefilterPass.cs:304` | the ease also visits sets without an eased level | survived | Equivalent. The shader skips the levels of a set without an eased level. The later start saves a dispatch on large maps. |
