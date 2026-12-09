# Material compilation and frame comparison

KG dynamic compilation and portable baking use `ShaderLibrary.ResolveSource` and
`ShaderSourceCompiler`. ReVS packages surface materials offline with the same frontend.
A package consists of SPIR-V plus its matching layout: do not mix a previous JSON
table with new bytecode. A material array uses consecutive 16-byte slots. The
declared GLSL type determines whether a lane contains float bits or an integer.
The surface material baker replaces a consumed vertex tint with a draw constant;
regular geometry still interpolates vertex color.

## Reproduce without changing an installed pack

- Build KG, ReVS and KenomaGMK with .NET 10. Use the hosts' existing licensed local
  asset packs. The engine does not contain the original game shaders or textures.
- From ReVS, set `KENOMA_DECLARATION_ASSETS` to the supplied declaration asset
  directory containing `Gimmicks` and `Shaders/custom.frag`. Run
  `python3 tools/compile_native_shaders.py --output <new-material-directory>`.
  The script resolves source locations and invokes KenomaGMK's MaterialBake.
  Runtime loads the resulting files from `Assets/Shaders/Materials/`.
- Run `python3 tools/build_proxy_shaders.py --check` from KenomaGMK to check the
  source/bytecode manifest for the built-in proxy and fullscreen geometry.
- Run KG with `--write-render-fixture <empty-fixture-directory>`. Run ReVS on the
  same GPU with `--compare-render-fixture <fixture-directory> --output <empty-results>`.
  These are executable arguments, not calls to a simulated renderer. ReVS also
  accepts `--assets <asset-directory>`. For KG/Metal compare against ReVS/Metal.
- KG draws a deterministic synthetic session, captures the unfiltered source
  and the final image, and records evaluated shader parameters. ReVS uploads
  the captured source, submits a textured world quad, and invokes its real frame
  entry. The comparison uses top-left RGBA8 and a per-channel tolerance of one.
  A source-resolution neutral/feedback image is replicated with nearest sampling
  for comparison with ReVS's presentation capture. Distorted outputs are required
  at the requested presentation resolution.
- The fixtures cover 640×360 and 1280×720, 320×180 and 640×360 sources (including a 320 → 640 → 320 transition on one device), nonzero distortion
  cases (including gray, a five-pass room glow chain and terminal quantization),
  and three ordered translated-proxy frames. Quantization also checks the five-level
  output against the same run without quantization.
  The final history frame is also rendered after a reset: a match with the warm
  version fails the negative control. This test does not establish parity for
  other GPUs, every effect combination, all HUD ordering or the original runner.

For additional host-specific checks run KG's `--smoke-text-ui` and ReVS's
`--verify-gpu`. In particular, ReVS tests application-vs-final capture, a
GUI split around the filter chain, and both orders of native proxy composition.


Both managed frame entries now call `RenderPipeline.CompileFrame`: capture of the
unfiltered proxy source, pre/post-proxy object draws, optional quantization, the
application snapshot, and pre/post-GUI composition are graph operations. Consumers
read the image designated by the operation; the application snapshot keeps the
source grid and final GUI capture uses the drawable content rectangle. The graph
does not assume the editable world and the game's interactive world share host
content or caching lifetimes.
