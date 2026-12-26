# Wheel Tuning traction

Press **2** in the driving view to scale the fitted tires’ forward and lateral grip from 100% to 200%. The measurements below describe the 100% baseline. At higher settings the multiplier scales peak and sliding friction together. Ground conditions still determine how much grip reaches each wheel.

## Why the tires felt slippery

The 21 vehicle definitions use three standard tire profiles. The Burro uses the medium crawler profile. At nominal load it reaches peak forward grip at 26% slip and peak sideways grip at a 14° slip angle. The driver can feel substantial sliding before reaching those peaks. Under heavy wheelspin the forward friction coefficient falls from 1.10 to 0.75, a 32% drop.

## What changed

Each wheel on the local player's authorized vehicle gets its own copy of the fitted tire curve. The response builds earlier on firm surfaces and more gradually on gravel, sand, mud and snow. On dirt the Burro's nominal peak moves to 19.24% slip and 10.36°. A sliding tire retains a little more force, while the peak coefficients stay the same. This applies at stock sizes too.

At 100%, ice, water and quicksand keep the original curves. Weather, tire upgrades, Tire Shop compounds and chains still affect grip through the game. The mod keeps the fitted load-sensitivity and combined-slip settings, rolling resistance and shared tire assets intact.

## Measurements in the game

The probe fed identical contact conditions to the game's original and revised Vehicle Physics Pro models. It tested 18 terrain labels, loads of 2,500 and 6,800 N, and six slip combinations at 10 m/s forward speed, 0.40 m rolling radius and zero camber.

These are force magnitudes in newtons at 6,800 N per wheel using the dry base surface grip. Each row isolates forward or sideways slip.

| Tire | Surface | Slip | Original | Revised |
| --- | --- | --- | ---: | ---: |
| Small camper | Dirt | 8% forward | 2,529 | 3,208 |
| Medium crawler | Dirt | 8% forward | 2,665 | 3,391 |
| Large work truck | Dirt | 8% forward | 3,100 | 3,933 |
| Medium crawler | Dirt | 5° sideways | 4,099 | 4,950 |
| Medium crawler | Dirt | 50% forward | 5,023 | 5,153 |
| Medium crawler | Mud | 8% forward | 1,060 | 1,096 |
| Medium crawler | Ice | 8% forward | 909 | 909 |

All four mounted Burro wheels also reported the revised dirt curve with the original force multiplier of 1.0. The calibration is a game-handling choice. These controlled model comparisons do not establish real-world stopping distances. Testing did not include a physical skidpad or a second human driver.

Vehicle Physics Pro explains how [tire slip and load affect force](https://vehiclephysics.com/blocks/tires/) and how [ground materials change grip and drag](https://vehiclephysics.com/components/ground-materials/).
