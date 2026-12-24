using LagoVista.MediaServices.Models;
using System;

namespace LagoVista.MediaServices.Managers
{
    /// <summary>
    /// Consistent default framing for a cropped, transparent Trexel presenter.
    /// PresenterScale is a fraction of the output canvas width.
    /// </summary>
    public static class TrexelPresenterLayout
    {
        public const double CompositionCanvasWidth = 1920.0;
        public const double CompositionCanvasHeight = 1080.0;
        public const double PresenterHeightRatio = 0.80;

        public static void FitAutomaticPresenter(VideoCompositionBlock block, int sourceWidth, int sourceHeight, bool portrait)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            if (sourceWidth <= 0 || sourceHeight <= 0)
                throw new ArgumentException("Automatic presenter fit requires valid cropped width and height metadata.");

            FitAutomaticPresenter(block, sourceWidth, sourceHeight, portrait ? VideoProductionAspectRatio.Portrait9x16 : VideoProductionAspectRatio.Landscape16x9);
        }

        public static void FitAutomaticPresenter(VideoCompositionBlock block, int sourceWidth, int sourceHeight, VideoProductionAspectRatio aspectRatio)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            if (sourceWidth <= 0 || sourceHeight <= 0)
                throw new ArgumentException("Automatic presenter fit requires valid cropped width and height metadata.");
            var canvasWidth = aspectRatio == VideoProductionAspectRatio.Portrait9x16 || aspectRatio == VideoProductionAspectRatio.Portrait4x5 || aspectRatio == VideoProductionAspectRatio.Square1x1 ? 1080.0 : aspectRatio == VideoProductionAspectRatio.Landscape5x4 ? 1350.0 : 1920.0;
            var canvasHeight = aspectRatio == VideoProductionAspectRatio.Portrait9x16 ? 1920.0 : aspectRatio == VideoProductionAspectRatio.Portrait4x5 ? 1350.0 : 1080.0;
            var targetRatio = (block.PresenterTargetHeightPercent ?? (canvasHeight > canvasWidth ? 80.0 : 88.0)) / 100.0;
            block.PresenterScale = Math.Min(1.0, canvasHeight * targetRatio * sourceWidth / sourceHeight / canvasWidth);
            if (block.PresenterBottomAnchored != false) block.PresenterPositionY = 1.0;
        }

        public static void FitCapabilityPresenter(VideoCompositionBlock block, int sourceWidth, int sourceHeight, bool portrait)
        {
            var canvasWidth = portrait ? CompositionCanvasHeight : CompositionCanvasWidth;
            var canvasHeight = portrait ? CompositionCanvasWidth : CompositionCanvasHeight;
            var targetHeight = canvasHeight * (portrait ? PresenterHeightRatio : 0.88);
            block.PresenterScale = Math.Min(1.0, targetHeight * sourceWidth / sourceHeight / canvasWidth);
            block.PresenterPositionY = 1.0;
        }

        public static void Apply(VideoCompositionBlock contentBlock, int sourceWidth, int sourceHeight)
        {
            if (contentBlock == null) throw new ArgumentNullException(nameof(contentBlock));
            if (sourceWidth <= 0) throw new ArgumentOutOfRangeException(nameof(sourceWidth));
            if (sourceHeight <= 0) throw new ArgumentOutOfRangeException(nameof(sourceHeight));

            // Fit the *cropped* video's frame to 80% of the composition height.
            // Width-based scaling is the layout contract shared by the preview
            // and FFmpeg assembly. Cap the width for unusually wide sources.
            var targetHeight = CompositionCanvasHeight * PresenterHeightRatio;
            var widthAtTargetHeight = targetHeight * sourceWidth / sourceHeight;
            var presenterWidth = Math.Min(CompositionCanvasWidth, widthAtTargetHeight);

            contentBlock.PresenterScale = presenterWidth / CompositionCanvasWidth;
            contentBlock.PresenterPositionX = 0.5;
            contentBlock.PresenterPositionY = 1.0;
        }
    }
}
