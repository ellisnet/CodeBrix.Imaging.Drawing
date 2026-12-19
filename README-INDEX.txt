================================================================================
README-INDEX: CodeBrix.Imaging.Drawing
Map of the README files in this repository
================================================================================

If you are an AI coding agent: find the NuGet package you are consuming below
and read its AGENT-README file in full. Read MAINTAINER-README.txt only if you
are changing this repository itself.

This repository produces THREE packages that are EITHER/OR alternatives -
they declare the same types in the same namespaces, so an application
references exactly one of them, never two. CodeBrix.Imaging.Drawing.ApacheLicenseForever
and its companion, CodeBrix.Imaging.Drawing.NoSkia.ApacheLicenseForever, are
published on nuget.org; the third,
CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever, is not published
yet (it waits for CodeBrix.GraphicsCore to be published).

AGENT-README FILES (consumer documentation, one per NuGet package)
------------------------------------------------------------------
  AGENT-README-SKIA.txt
      CodeBrix.Imaging.Drawing.ApacheLicenseForever — stroke-based drawing,
      painting and highlighting on SkiaSharp canvases, with calibrated
      resolution-independent strokes, layers, geometric primitives,
      PNG/JPEG export, and an SVG renderer.
  AGENT-README-NOSKIA.txt
      CodeBrix.Imaging.Drawing.NoSkia.ApacheLicenseForever (the companion
      package) — the same drawing-session and SVG API with zero native
      dependencies, plus a fully managed drawing engine.
  AGENT-README-GRAPHICSCORE.txt
      CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever — the same
      drawing-session and SVG API on CodeBrix.GraphicsCore (Skia with the
      Graphite GPU renderer on WebGPU) instead of SkiaSharp; sessions also
      render straight onto GPU surfaces.

MAINTAINER AND EXTRAS
---------------------
  MAINTAINER-README.txt
      Building, testing, packaging, versioning and provenance notes for
      maintainers.
  EXTRAS-README.txt
      Samples, tools and other non-package content in this repository.

GENERAL
-------
  README.md
      Human-facing overview shown on GitHub and nuget.org.
  README-INDEX.txt
      This file.
  THIRD-PARTY-NOTICES.txt
      What came from where, and under which licences. Ships inside all
      three packages.
  src/CodeBrix.Imaging.Drawing.NoSkia.Svg/VENDORED-NOTICES.txt
      The notices carried forward with the vendored SVG scene compiler (one
      copy, compiled into the SVG assemblies of all three packages).
