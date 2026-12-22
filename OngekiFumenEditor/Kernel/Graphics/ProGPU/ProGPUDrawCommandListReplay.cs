using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands.DefaultDrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Utils;
using ProGPU.Backend;
using ProGPU.Scene;
using ProGPU.Vector;
using SceneDrawingContext = ProGPU.Scene.DrawingContext;
using SceneRect = ProGPU.Scene.Rect;
using static OngekiFumenEditor.Kernel.Graphics.ILineDrawing;

namespace OngekiFumenEditor.Kernel.Graphics.ProGPU
{
    internal sealed class ProGPUDrawCommandListReplay
    {
        private const int MeshGradientSegmentThreshold = 64;
        private const int MaxCachedBrushes = 256;
        private const int MaxCachedPens = 256;
        private const int MaxTotalPooledPatchElements = 8192;

        private static readonly SolidColorBrush WhiteBrush = new(Vector4.One);

        private sealed class PatchArrayBucket
        {
            public readonly List<TexturePatch[]> Arrays = new(2);
            public int Used;
        }

        private readonly record struct ReplayLineSegment(
            Vector2 StartPoint,
            Vector2 EndPoint,
            Vector4 StartColor,
            Vector4 EndColor,
            VertexDash Dash,
            float Length)
        {
            public bool IsGradient => StartColor != EndColor;
        }

        private readonly record struct LineRun(
            int StartIndex,
            int Count,
            Vector4 Color,
            VertexDash Dash,
            bool HasGradient,
            bool IsContinuousPolyline);

        private readonly record struct SolidLinePenKey(Vector4 Color, float LineWidth, VertexDash Dash);

        private readonly record struct CirclePenKey(Vector4 Color, float Thickness);

        private readonly Stack<Matrix4x4> modelMatrixStack = new();
        private readonly Stack<Matrix4x4> viewMatrixStack = new();
        private readonly Stack<Matrix4x4> projectionMatrixStack = new();

        private readonly List<ReplayLineSegment> lineSegments = new(256);
        private readonly List<LineRun> lineRuns = new(64);
        private readonly List<Vector2> polylinePointsBuffer = new(256);
        private readonly List<Vector2> polygonPositions = new(128);
        private readonly List<Vector4> polygonColors = new(128);
        private readonly List<ushort> polygonIndices = new(256);
        private readonly List<TexturePatch> texturePatchBuffer = new(128);

        private readonly Dictionary<Vector4, SolidColorBrush> solidBrushCache = new();
        private readonly Dictionary<SolidLinePenKey, Pen> solidLinePenCache = new();
        private readonly Dictionary<CirclePenKey, Pen> circlePenCache = new();
        private readonly Dictionary<int, PatchArrayBucket> patchArrayPools = new();
        private readonly List<PatchArrayBucket> patchArrayBucketList = new(8);
        private readonly List<GpuTexture> deferredTextureDisposals = new();
        private int totalPooledPatchElements;

        private IPerfomenceMonitor performanceMonitor = DummyPerformenceMonitor.Instance;
        private WgpuContext gpuContext;
        private Compositor compositor;
        private ProGPUStringDrawing stringDrawing;

        private VisibleRect viewRelativeRect;
        private float renderScaleX = 1f;
        private float renderScaleY = 1f;
        private Matrix4x4 viewportTransform;
        private Matrix4x4 ndcToPixelTransform;
        private Matrix4x4 currentModelMatrix;
        private Matrix4x4 currentViewMatrix;
        private Matrix4x4 currentProjectionMatrix;
        private Matrix4x4 cachedBaseTransform;
        private bool baseTransformDirty;

        private Matrix4x4 BaseTransform
        {
            get
            {
                if (baseTransformDirty)
                {
                    var projectionToPixel = (currentProjectionMatrix == default || currentProjectionMatrix.IsIdentity)
                        ? viewportTransform
                        : currentProjectionMatrix * ndcToPixelTransform;
                    cachedBaseTransform = currentModelMatrix * currentViewMatrix * projectionToPixel;
                    baseTransformDirty = false;
                }

                return cachedBaseTransform;
            }
        }

        public void DrainDeferredTextureDisposals()
        {
            if (deferredTextureDisposals.Count == 0)
                return;

            for (var i = 0; i < deferredTextureDisposals.Count; i++)
            {
                var texture = deferredTextureDisposals[i];
                if (texture is not null && !texture.IsDisposed)
                    texture.Dispose();
            }

            deferredTextureDisposals.Clear();
        }

        public void ResetState()
        {
            DrainDeferredTextureDisposals();
            performanceMonitor = DummyPerformenceMonitor.Instance;
            gpuContext = null;
            compositor = null;
            stringDrawing = null;
            renderScaleX = 1f;
            renderScaleY = 1f;
            modelMatrixStack.Clear();
            viewMatrixStack.Clear();
            projectionMatrixStack.Clear();
            lineSegments.Clear();
            lineRuns.Clear();
            polylinePointsBuffer.Clear();
            polygonPositions.Clear();
            polygonColors.Clear();
            polygonIndices.Clear();
            texturePatchBuffer.Clear();
            patchArrayPools.Clear();
            patchArrayBucketList.Clear();
            totalPooledPatchElements = 0;
        }

        private void Configure(
            IPerfomenceMonitor performanceMonitor,
            DrawCommandListFrameState frameState,
            WgpuContext gpuContext,
            Compositor compositor,
            ProGPUStringDrawing stringDrawing)
        {
            this.performanceMonitor = performanceMonitor ?? DummyPerformenceMonitor.Instance;
            this.gpuContext = gpuContext ?? throw new ArgumentNullException(nameof(gpuContext));
            this.compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
            this.stringDrawing = stringDrawing ?? throw new ArgumentNullException(nameof(stringDrawing));

            modelMatrixStack.Clear();
            viewMatrixStack.Clear();
            projectionMatrixStack.Clear();
            for (var i = 0; i < patchArrayBucketList.Count; i++)
                patchArrayBucketList[i].Used = 0;

            currentModelMatrix = frameState.ModelMatrix;
            currentViewMatrix = frameState.ViewMatrix;
            currentProjectionMatrix = frameState.ProjectionMatrix;
            renderScaleX = frameState.RenderScaleX > 0f && float.IsFinite(frameState.RenderScaleX) ? frameState.RenderScaleX : 1f;
            renderScaleY = frameState.RenderScaleY > 0f && float.IsFinite(frameState.RenderScaleY) ? frameState.RenderScaleY : 1f;

            viewRelativeRect = new VisibleRect(
                new Vector2(frameState.ViewWidth, 0),
                new Vector2(0, frameState.ViewHeight));
            var halfW = frameState.ViewWidth * 0.5f;
            var halfH = frameState.ViewHeight * 0.5f;
            viewportTransform =
                Matrix4x4.CreateScale(1f, -1f, 1f) *
                Matrix4x4.CreateTranslation(halfW, halfH, 0f) *
                Matrix4x4.CreateScale(renderScaleX, renderScaleY, 1f);
            ndcToPixelTransform =
                Matrix4x4.CreateScale(halfW, -halfH, 1f) *
                Matrix4x4.CreateTranslation(halfW, halfH, 0f) *
                Matrix4x4.CreateScale(renderScaleX, renderScaleY, 1f);
            baseTransformDirty = true;
        }

        public void Present(
            SceneDrawingContext context,
            IPerfomenceMonitor performanceMonitor,
            DrawCommandListFrameState frameState,
            WgpuContext gpuContext,
            Compositor compositor,
            ProGPUStringDrawing stringDrawing,
            IReadOnlyList<DrawCommand> commands)
        {
            Configure(performanceMonitor, frameState, gpuContext, compositor, stringDrawing);
            Present(context, commands);
        }

        public void Present(SceneDrawingContext context, IReadOnlyList<DrawCommand> commands)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(commands);

            var monitor = performanceMonitor;
            var count = commands.Count;
            for (var i = 0; i < count; i++)
            {
                var command = commands[i];
                monitor.OnBeginDrawCommand(command);
                try
                {
                    Present(context, command);
                }
                finally
                {
                    monitor.OnAfterDrawCommand(command);
                }
            }
        }

        private void Present(SceneDrawingContext context, DrawCommand command)
        {
            switch (command)
            {
                case SetCurrentModelMatrixCommand setCurrentModelMatrixCommand:
                    SetCurrentModelMatrix(setCurrentModelMatrixCommand.Matrix);
                    break;
                case SetCurrentViewMatrixCommand setCurrentViewMatrixCommand:
                    SetCurrentViewMatrix(setCurrentViewMatrixCommand.Matrix);
                    break;
                case SetCurrentProjectionMatrixCommand setCurrentProjectionMatrixCommand:
                    SetCurrentProjectionMatrix(setCurrentProjectionMatrixCommand.Matrix);
                    break;
                case SetCurrentRectCommand setCurrentRectCommand:
                    viewRelativeRect = setCurrentRectCommand.Rect;
                    break;
                case PushModelMatrixCommand pushModelMatrixCommand:
                    modelMatrixStack.Push(currentModelMatrix);
                    SetCurrentModelMatrix(pushModelMatrixCommand.Matrix);
                    break;
                case PushViewMatrixCommand pushViewMatrixCommand:
                    viewMatrixStack.Push(currentViewMatrix);
                    SetCurrentViewMatrix(pushViewMatrixCommand.Matrix);
                    break;
                case PushProjectionMatrixCommand pushProjectionMatrixCommand:
                    projectionMatrixStack.Push(currentProjectionMatrix);
                    SetCurrentProjectionMatrix(pushProjectionMatrixCommand.Matrix);
                    break;
                case PopModelMatrixCommand:
                    SetCurrentModelMatrix(PopMatrix(modelMatrixStack, nameof(PopModelMatrixCommand)));
                    break;
                case PopViewMatrixCommand:
                    SetCurrentViewMatrix(PopMatrix(viewMatrixStack, nameof(PopViewMatrixCommand)));
                    break;
                case PopProjectionMatrixCommand:
                    SetCurrentProjectionMatrix(PopMatrix(projectionMatrixStack, nameof(PopProjectionMatrixCommand)));
                    break;
                case DrawLinesCommand drawLinesCommand:
                    DrawLines(context, drawLinesCommand.Points, drawLinesCommand.LineWidth);
                    break;
                case DrawSimpleLinesCommand drawSimpleLinesCommand:
                    DrawLines(context, drawSimpleLinesCommand.Points, drawSimpleLinesCommand.LineWidth);
                    break;
                case DrawTextureCommand drawTextureCommand:
                    DrawTextures(context, drawTextureCommand.Texture, drawTextureCommand.Instances, highlight: false);
                    break;
                case DrawBatchTextureCommand drawBatchTextureCommand:
                    DrawTextures(context, drawBatchTextureCommand.Texture, drawBatchTextureCommand.Instances, highlight: false);
                    break;
                case DrawHighlightBatchTextureCommand drawHighlightBatchTextureCommand:
                    DrawTextures(context, drawHighlightBatchTextureCommand.Texture, drawHighlightBatchTextureCommand.Instances, highlight: true);
                    break;
                case DrawCirclesCommand drawCirclesCommand:
                    DrawCircles(context, drawCirclesCommand);
                    break;
                case DrawPolygonCommand drawPolygonCommand:
                    DrawPolygon(context, drawPolygonCommand);
                    break;
                case DrawStringCommand drawStringCommand:
                    stringDrawing.Draw(
                        context,
                        performanceMonitor,
                        drawStringCommand.Text,
                        drawStringCommand.Position,
                        drawStringCommand.Scale,
                        drawStringCommand.FontSize,
                        drawStringCommand.Rotate,
                        drawStringCommand.Color,
                        drawStringCommand.Origin,
                        drawStringCommand.Style,
                        drawStringCommand.FontHandle,
                        BaseTransform,
                        out _);
                    break;
                case DrawBeamCommand drawBeamCommand:
                    DrawBeam(context, drawBeamCommand);
                    break;
                default:
                    throw new NotSupportedException($"Unsupported draw command type: {command.GetType().FullName}");
            }
        }

        private void SetCurrentModelMatrix(Matrix4x4 matrix)
        {
            currentModelMatrix = matrix;
            baseTransformDirty = true;
        }

        private void SetCurrentViewMatrix(Matrix4x4 matrix)
        {
            currentViewMatrix = matrix;
            baseTransformDirty = true;
        }

        private void SetCurrentProjectionMatrix(Matrix4x4 matrix)
        {
            currentProjectionMatrix = matrix;
            baseTransformDirty = true;
        }

        private TexturePatch[] RentPatchArray(int length)
        {
            if (patchArrayPools.TryGetValue(length, out var bucket) && bucket.Used < bucket.Arrays.Count)
            {
                return bucket.Arrays[bucket.Used++];
            }

            var array = new TexturePatch[length];
            if (totalPooledPatchElements + length <= MaxTotalPooledPatchElements)
            {
                if (bucket is null)
                {
                    bucket = new PatchArrayBucket();
                    patchArrayPools[length] = bucket;
                    patchArrayBucketList.Add(bucket);
                }

                bucket.Arrays.Add(array);
                bucket.Used++;
                totalPooledPatchElements += length;
            }

            return array;
        }

        private static Matrix4x4 PopMatrix(Stack<Matrix4x4> stack, string commandName)
        {
            if (stack.Count == 0)
                throw new InvalidOperationException($"{commandName} called without a matching push.");

            return stack.Pop();
        }

        private SolidColorBrush GetOrCreateSolidBrush(Vector4 color)
        {
            if (IsOpaqueWhite(color))
                return WhiteBrush;

            if (solidBrushCache.TryGetValue(color, out var brush))
                return brush;

            if (solidBrushCache.Count >= MaxCachedBrushes)
                solidBrushCache.Clear();

            brush = new SolidColorBrush(color);
            solidBrushCache[color] = brush;
            return brush;
        }

        private Pen GetOrCreateSolidLinePen(Vector4 color, float lineWidth, VertexDash dash)
        {
            var key = new SolidLinePenKey(color, lineWidth, dash);
            if (solidLinePenCache.TryGetValue(key, out var pen))
                return pen;

            if (solidLinePenCache.Count >= MaxCachedPens)
                solidLinePenCache.Clear();

            pen = new Pen(GetOrCreateSolidBrush(color), lineWidth, PenLineJoin.Miter)
            {
                StartLineCap = PenLineCap.Flat,
                EndLineCap = PenLineCap.Flat,
                DashCap = PenLineCap.Flat
            };
            ApplyDash(pen, dash, lineWidth);
            solidLinePenCache[key] = pen;
            return pen;
        }

        private Pen GetOrCreateCirclePen(Vector4 color, float thickness)
        {
            var key = new CirclePenKey(color, thickness);
            if (circlePenCache.TryGetValue(key, out var pen))
                return pen;

            if (circlePenCache.Count >= MaxCachedPens)
                circlePenCache.Clear();

            pen = new Pen(GetOrCreateSolidBrush(color), thickness);
            circlePenCache[key] = pen;
            return pen;
        }

        private void DrawLines(SceneDrawingContext context, IReadOnlyList<LineVertex> points, float lineWidth)
        {
            if (points.Count < 2 || !(lineWidth > 0f))
                return;

            BuildLineSegments(points, out var gradientSegmentCount, out var hasDashedSegment);
            if (lineSegments.Count == 0)
                return;

            var baseTransform = BaseTransform;
            if (gradientSegmentCount >= MeshGradientSegmentThreshold && !hasDashedSegment)
            {
                DrawMeshFallback(context, lineWidth, baseTransform);
                return;
            }

            BuildLineRuns();

            for (var runIndex = 0; runIndex < lineRuns.Count; runIndex++)
            {
                var run = lineRuns[runIndex];
                if (run.HasGradient)
                {
                    DrawGradientRun(context, run, lineWidth, baseTransform);
                }
                else
                {
                    DrawSolidRun(context, run, lineWidth, baseTransform);
                }
            }
        }

        private void BuildLineSegments(
            IReadOnlyList<LineVertex> points,
            out int gradientSegmentCount,
            out bool hasDashedSegment)
        {
            lineSegments.Clear();
            gradientSegmentCount = 0;
            hasDashedSegment = false;

            var count = points.Count;
            for (var i = 0; i < count - 1; i++)
            {
                var start = points[i];
                var end = points[i + 1];

                // Skip fully transparent bridge connectors used to separate disconnected polylines.
                if (start.Color.W <= 0f && end.Color.W <= 0f)
                    continue;

                var length = Vector2.Distance(start.Point, end.Point);
                if (!float.IsFinite(length) || !(length > 0f))
                    continue;

                var dash = NormalizeDash(start.Dash);
                if (IsDashed(dash))
                    hasDashedSegment = true;
                if (start.Color != end.Color)
                    gradientSegmentCount++;

                lineSegments.Add(new ReplayLineSegment(
                    start.Point,
                    end.Point,
                    start.Color,
                    end.Color,
                    dash,
                    length));
            }
        }

        private void BuildLineRuns()
        {
            lineRuns.Clear();
            var hasCurrent = false;

            var segments = CollectionsMarshal.AsSpan(lineSegments);
            for (var segmentIndex = 0; segmentIndex < segments.Length; segmentIndex++)
            {
                ref readonly var segment = ref segments[segmentIndex];
                var isGradient = segment.IsGradient;
                var color = segment.StartColor;
                var dash = segment.Dash;

                if (hasCurrent && !isGradient && !lineRuns[^1].HasGradient &&
                    lineRuns[^1].Color == color && lineRuns[^1].Dash == dash)
                {
                    var run = lineRuns[^1];
                    var previousEnd = segments[run.StartIndex + run.Count - 1].EndPoint;
                    run = run with
                    {
                        Count = run.Count + 1,
                        IsContinuousPolyline = run.IsContinuousPolyline && previousEnd == segment.StartPoint
                    };
                    lineRuns[^1] = run;
                    continue;
                }

                lineRuns.Add(new LineRun(
                    segmentIndex,
                    1,
                    color,
                    dash,
                    isGradient,
                    !isGradient));
                hasCurrent = true;
                if (isGradient)
                    hasCurrent = false;
            }
        }

        private void DrawGradientRun(SceneDrawingContext context, LineRun run, float lineWidth, Matrix4x4 baseTransform)
        {
            var segments = CollectionsMarshal.AsSpan(lineSegments);
            var endExclusive = run.StartIndex + run.Count;
            for (var i = run.StartIndex; i < endExclusive; i++)
            {
                ref readonly var segment = ref segments[i];
                // Compositor evaluates LinearGradientBrush in post-baseTransform screen pixel space.
                var transformedStart = Vector2.Transform(segment.StartPoint, baseTransform);
                var transformedEnd = Vector2.Transform(segment.EndPoint, baseTransform);
                var brush = new LinearGradientBrush(
                    transformedStart,
                    transformedEnd,
                    new[]
                    {
                        new GradientStop(segment.StartColor, 0f),
                        new GradientStop(segment.EndColor, 1f)
                    });
                var pen = new Pen(brush, lineWidth, PenLineJoin.Miter)
                {
                    StartLineCap = PenLineCap.Flat,
                    EndLineCap = PenLineCap.Flat,
                    DashCap = PenLineCap.Flat
                };
                ApplyDash(pen, segment.Dash, lineWidth);

                context.DrawLine(pen, segment.StartPoint, segment.EndPoint, baseTransform);
                performanceMonitor.CountDrawCall();
            }
        }

        private void DrawSolidRun(SceneDrawingContext context, LineRun run, float lineWidth, Matrix4x4 baseTransform)
        {
            var pen = GetOrCreateSolidLinePen(run.Color, lineWidth, run.Dash);
            var dashed = IsDashed(run.Dash);
            var segments = CollectionsMarshal.AsSpan(lineSegments).Slice(run.StartIndex, run.Count);

            if (!dashed)
            {
                if (segments.Length == 1)
                {
                    context.DrawLine(pen, segments[0].StartPoint, segments[0].EndPoint, baseTransform);
                    performanceMonitor.CountDrawCall();
                    return;
                }

                if (run.IsContinuousPolyline)
                {
                    EmitZeroAllocPolyline(context, pen, segments, baseTransform);
                    performanceMonitor.CountDrawCall();
                    return;
                }

                // Disconnected solid sub-chains: emit each contiguous sub-chain via zero-alloc DrawLine / DrawPolyline.
                var idx = 0;
                while (idx < segments.Length)
                {
                    var chainStart = idx;
                    var prevEnd = segments[idx].EndPoint;
                    idx++;
                    while (idx < segments.Length && segments[idx].StartPoint == prevEnd)
                    {
                        prevEnd = segments[idx].EndPoint;
                        idx++;
                    }

                    var chainSlice = segments.Slice(chainStart, idx - chainStart);
                    if (chainSlice.Length == 1)
                        context.DrawLine(pen, chainSlice[0].StartPoint, chainSlice[0].EndPoint, baseTransform);
                    else
                        EmitZeroAllocPolyline(context, pen, chainSlice, baseTransform);
                }

                performanceMonitor.CountDrawCall();
                return;
            }

            if (segments.Length == 1)
            {
                context.DrawLine(pen, segments[0].StartPoint, segments[0].EndPoint, baseTransform);
                performanceMonitor.CountDrawCall();
                return;
            }

            var path = new PathGeometry { FillRule = FillRule.Nonzero };
            for (var i = 0; i < segments.Length; i++)
            {
                ref readonly var segment = ref segments[i];
                var figure = new PathFigure(segment.StartPoint, isClosed: false)
                {
                    IsFilled = false
                };
                figure.Segments.Add(new LineSegment(segment.EndPoint));
                path.Figures.Add(figure);
            }

            context.DrawPath(null, pen, path, baseTransform);
            performanceMonitor.CountDrawCall();
        }

        private void EmitZeroAllocPolyline(
            SceneDrawingContext context,
            Pen pen,
            ReadOnlySpan<ReplayLineSegment> contiguousSegments,
            Matrix4x4 baseTransform)
        {
            var pointCount = contiguousSegments.Length + 1;
            polylinePointsBuffer.Clear();
            if (polylinePointsBuffer.Capacity < pointCount)
                polylinePointsBuffer.Capacity = pointCount;

            polylinePointsBuffer.Add(contiguousSegments[0].StartPoint);
            for (var i = 0; i < contiguousSegments.Length; i++)
                polylinePointsBuffer.Add(contiguousSegments[i].EndPoint);

            var srcSpan = CollectionsMarshal.AsSpan(polylinePointsBuffer);
            var pointBuffer = context.PointBuffer;
            var offset = pointBuffer.Count;
            var required = offset + pointCount;
            if (pointBuffer.Capacity < required)
                pointBuffer.Capacity = Math.Max(required, pointBuffer.Capacity * 2);
            CollectionsMarshal.SetCount(pointBuffer, required);
            srcSpan.CopyTo(CollectionsMarshal.AsSpan(pointBuffer).Slice(offset, pointCount));

            context.Commands.Add(new RenderCommand
            {
                Type = RenderCommandType.DrawPolyline,
                Pen = pen,
                PointBufferOffset = offset,
                PointBufferCount = pointCount,
                IsClosed = false,
                Transform = baseTransform,
                IsPenThicknessLocal = true,
                GeometryCache = null
            });
        }

        private void DrawMeshFallback(SceneDrawingContext context, float lineWidth, Matrix4x4 baseTransform)
        {
            var segments = CollectionsMarshal.AsSpan(lineSegments);
            var useIndexed = segments.Length <= (ushort.MaxValue / 8);
            var requiredVertices = useIndexed ? segments.Length * 8 : segments.Length * 18;
            var requiredIndices = useIndexed ? segments.Length * 18 : 0;

            polygonPositions.Clear();
            polygonColors.Clear();
            polygonIndices.Clear();
            if (polygonPositions.Capacity < requiredVertices)
                polygonPositions.Capacity = requiredVertices;
            if (polygonColors.Capacity < requiredVertices)
                polygonColors.Capacity = requiredVertices;
            if (requiredIndices > 0 && polygonIndices.Capacity < requiredIndices)
                polygonIndices.Capacity = requiredIndices;

            var axisScale = Math.Max(0.001f, MaxAxisScale(baseTransform));
            var feather = 1.0f / axisScale;
            var halfWidth = lineWidth * 0.5f;
            var innerHalf = Math.Max(0f, halfWidth - feather * 0.5f);
            var outerHalf = halfWidth + feather * 0.5f;

            if (useIndexed)
            {
                CollectionsMarshal.SetCount(polygonPositions, requiredVertices);
                CollectionsMarshal.SetCount(polygonColors, requiredVertices);
                CollectionsMarshal.SetCount(polygonIndices, requiredIndices);
                var posSpan = CollectionsMarshal.AsSpan(polygonPositions);
                var colSpan = CollectionsMarshal.AsSpan(polygonColors);
                var idxSpan = CollectionsMarshal.AsSpan(polygonIndices);

                for (var i = 0; i < segments.Length; i++)
                {
                    ref readonly var seg = ref segments[i];
                    var delta = seg.EndPoint - seg.StartPoint;
                    var normal = new Vector2(-delta.Y, delta.X) / seg.Length;

                    var inner = normal * innerHalf;
                    var outer = normal * outerHalf;

                    var sCol = seg.StartColor;
                    var eCol = seg.EndColor;
                    var sTrans = new Vector4(sCol.X, sCol.Y, sCol.Z, 0f);
                    var eTrans = new Vector4(eCol.X, eCol.Y, eCol.Z, 0f);

                    var vBase = i * 8;
                    posSpan[vBase + 0] = seg.StartPoint - outer;
                    posSpan[vBase + 1] = seg.StartPoint - inner;
                    posSpan[vBase + 2] = seg.StartPoint + inner;
                    posSpan[vBase + 3] = seg.StartPoint + outer;
                    posSpan[vBase + 4] = seg.EndPoint - outer;
                    posSpan[vBase + 5] = seg.EndPoint - inner;
                    posSpan[vBase + 6] = seg.EndPoint + inner;
                    posSpan[vBase + 7] = seg.EndPoint + outer;

                    colSpan[vBase + 0] = sTrans;
                    colSpan[vBase + 1] = sCol;
                    colSpan[vBase + 2] = sCol;
                    colSpan[vBase + 3] = sTrans;
                    colSpan[vBase + 4] = eTrans;
                    colSpan[vBase + 5] = eCol;
                    colSpan[vBase + 6] = eCol;
                    colSpan[vBase + 7] = eTrans;

                    var uBase = (ushort)vBase;
                    var iBase = i * 18;
                    // Left AA feather quad
                    idxSpan[iBase + 0] = (ushort)(uBase + 0);
                    idxSpan[iBase + 1] = (ushort)(uBase + 4);
                    idxSpan[iBase + 2] = (ushort)(uBase + 5);
                    idxSpan[iBase + 3] = (ushort)(uBase + 0);
                    idxSpan[iBase + 4] = (ushort)(uBase + 5);
                    idxSpan[iBase + 5] = (ushort)(uBase + 1);
                    // Solid core quad
                    idxSpan[iBase + 6] = (ushort)(uBase + 1);
                    idxSpan[iBase + 7] = (ushort)(uBase + 5);
                    idxSpan[iBase + 8] = (ushort)(uBase + 6);
                    idxSpan[iBase + 9] = (ushort)(uBase + 1);
                    idxSpan[iBase + 10] = (ushort)(uBase + 6);
                    idxSpan[iBase + 11] = (ushort)(uBase + 2);
                    // Right AA feather quad
                    idxSpan[iBase + 12] = (ushort)(uBase + 2);
                    idxSpan[iBase + 13] = (ushort)(uBase + 6);
                    idxSpan[iBase + 14] = (ushort)(uBase + 7);
                    idxSpan[iBase + 15] = (ushort)(uBase + 2);
                    idxSpan[iBase + 16] = (ushort)(uBase + 7);
                    idxSpan[iBase + 17] = (ushort)(uBase + 3);
                }

                var indexedMesh = new VertexMesh2D(
                    VertexMeshTopology.Triangles,
                    posSpan,
                    colors: colSpan,
                    indices: idxSpan);
                context.DrawVertexMesh(
                    WhiteBrush,
                    indexedMesh,
                    VertexColorBlendMode.Modulate,
                    baseTransform);
                performanceMonitor.CountDrawCall();
                return;
            }

            for (var i = 0; i < segments.Length; i++)
            {
                ref readonly var seg = ref segments[i];
                var delta = seg.EndPoint - seg.StartPoint;
                var normal = new Vector2(-delta.Y, delta.X) / seg.Length;

                var inner = normal * innerHalf;
                var outer = normal * outerHalf;

                var sInnerA = seg.StartPoint - inner;
                var sInnerB = seg.StartPoint + inner;
                var eInnerA = seg.EndPoint - inner;
                var eInnerB = seg.EndPoint + inner;

                var sOuterA = seg.StartPoint - outer;
                var sOuterB = seg.StartPoint + outer;
                var eOuterA = seg.EndPoint - outer;
                var eOuterB = seg.EndPoint + outer;

                var sCol = seg.StartColor;
                var eCol = seg.EndColor;
                var sTrans = new Vector4(sCol.X, sCol.Y, sCol.Z, 0f);
                var eTrans = new Vector4(eCol.X, eCol.Y, eCol.Z, 0f);

                AppendMeshQuad(sOuterA, eOuterA, eInnerA, sInnerA, sTrans, eTrans, eCol, sCol);
                AppendMeshQuad(sInnerA, eInnerA, eInnerB, sInnerB, sCol, eCol, eCol, sCol);
                AppendMeshQuad(sInnerB, eInnerB, eOuterB, sOuterB, sCol, eCol, eTrans, sTrans);
            }

            if (polygonPositions.Count == 0)
                return;

            var mesh = new VertexMesh2D(
                VertexMeshTopology.Triangles,
                CollectionsMarshal.AsSpan(polygonPositions),
                colors: CollectionsMarshal.AsSpan(polygonColors));
            context.DrawVertexMesh(
                WhiteBrush,
                mesh,
                VertexColorBlendMode.Modulate,
                baseTransform);
            performanceMonitor.CountDrawCall();
        }

        private void AppendMeshQuad(
            Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
            Vector4 c0, Vector4 c1, Vector4 c2, Vector4 c3)
        {
            polygonPositions.Add(p0);
            polygonPositions.Add(p1);
            polygonPositions.Add(p2);
            polygonPositions.Add(p0);
            polygonPositions.Add(p2);
            polygonPositions.Add(p3);

            polygonColors.Add(c0);
            polygonColors.Add(c1);
            polygonColors.Add(c2);
            polygonColors.Add(c0);
            polygonColors.Add(c2);
            polygonColors.Add(c3);
        }

        private static void ApplyDash(Pen pen, VertexDash dash, float lineWidth)
        {
            if (!IsDashed(dash))
                return;

            pen.SetDashPattern(new[]
            {
                (double)dash.DashSize / lineWidth,
                (double)dash.GapSize / lineWidth
            });
        }

        private void DrawCircles(SceneDrawingContext context, DrawCirclesCommand command)
        {
            var baseTransform = BaseTransform;
            var instances = command.Instances;
            var count = instances.Count;
            var monitor = performanceMonitor;

            for (var i = 0; i < count; i++)
            {
                var instance = instances[i];
                if (instance.IsSolid)
                {
                    context.DrawEllipse(
                        GetOrCreateSolidBrush(instance.Color),
                        null,
                        instance.Point,
                        instance.Radius,
                        instance.Radius,
                        baseTransform);
                }
                else
                {
                    var thickness = instance.HollowLineWidth > 0f
                        ? instance.HollowLineWidth
                        : Pen.HairlineThickness;
                    context.DrawEllipse(
                        null,
                        GetOrCreateCirclePen(instance.Color, thickness),
                        instance.Point,
                        instance.Radius,
                        instance.Radius,
                        baseTransform);
                }

                monitor.CountDrawCall();
            }
        }

        private void DrawPolygon(SceneDrawingContext context, DrawPolygonCommand command)
        {
            var topology = command.Primitive switch
            {
                Primitive.Triangles => VertexMeshTopology.Triangles,
                Primitive.TriangleStrip => VertexMeshTopology.TriangleStrip,
                _ => throw new NotSupportedException($"Unsupported polygon primitive: {command.Primitive}")
            };

            var vertices = command.Vertices;
            var count = vertices.Count;
            polygonPositions.Clear();
            polygonColors.Clear();
            if (polygonPositions.Capacity < count)
                polygonPositions.Capacity = count;
            if (polygonColors.Capacity < count)
                polygonColors.Capacity = count;

            for (var i = 0; i < count; i++)
            {
                var vertex = vertices[i];
                polygonPositions.Add(vertex.Point);
                polygonColors.Add(vertex.Color);
            }

            var mesh = new VertexMesh2D(
                topology,
                CollectionsMarshal.AsSpan(polygonPositions),
                colors: CollectionsMarshal.AsSpan(polygonColors));
            context.DrawVertexMesh(
                WhiteBrush,
                mesh,
                VertexColorBlendMode.Modulate,
                BaseTransform);
            performanceMonitor.CountDrawCall();
        }

        private GpuTexture ResolveTexture(IImage texture)
        {
            if (texture is not ProGPUImage image)
                throw new InvalidOperationException($"Texture must be ProGPUImage, actual={texture?.GetType().FullName}.");
            return image.GetOrCreateTexture(gpuContext);
        }

        private void DrawTextures(
            SceneDrawingContext context,
            IImage texture,
            IReadOnlyList<TextureInstance> instances,
            bool highlight)
        {
            if (texture is not ProGPUImage image)
                throw new InvalidOperationException($"Texture must be ProGPUImage, actual={texture?.GetType().FullName}.");

            var baseTransform = BaseTransform;
            GpuTexture gpuTexture;
            if (highlight)
            {
                // Highlight blur runs in native texture space; baseTransform already scales the drawn sprite by DPI/model zoom.
                const float sigma = 5f;
                gpuTexture = image.GetOrCreateHighlightTexture(gpuContext, compositor, sigma, deferredTextureDisposals);
            }
            else
            {
                gpuTexture = image.GetOrCreateTexture(gpuContext);
            }

            texturePatchBuffer.Clear();
            var instanceCount = instances.Count;
            if (texturePatchBuffer.Capacity < instanceCount)
                texturePatchBuffer.Capacity = instanceCount;

            var sourceRect = new SceneRect(0f, 0f, gpuTexture.Width, gpuTexture.Height);
            var monitor = performanceMonitor;
            for (var i = 0; i < instanceCount; i++)
            {
                var instance = instances[i];
                var size = instance.Size;
                if (!float.IsFinite(size.X) || !float.IsFinite(size.Y) || size.X == 0f || size.Y == 0f)
                    continue;

                var width = Math.Abs(size.X);
                var height = Math.Abs(size.Y);
                var destination = new SceneRect(-width / 2f, -height / 2f, width, height);
                var spriteTransform =
                    Matrix3x2.CreateScale(Math.Sign(size.X), -Math.Sign(size.Y)) *
                    Matrix3x2.CreateRotation(instance.Rotation) *
                    Matrix3x2.CreateTranslation(instance.Position);

                Vector4? patchColor = highlight || IsOpaqueWhite(instance.Color)
                    ? null
                    : instance.Color;
                texturePatchBuffer.Add(new TexturePatch(
                    sourceRect,
                    destination,
                    spriteTransform,
                    color: patchColor,
                    colorBlendMode: VertexColorBlendMode.Modulate));
                monitor.CountDrawCall();
            }

            if (texturePatchBuffer.Count == 0)
                return;

            var patches = RentPatchArray(texturePatchBuffer.Count);
            CollectionsMarshal.AsSpan(texturePatchBuffer).CopyTo(patches);

            context.Commands.Add(new RenderCommand
            {
                Type = RenderCommandType.DrawTexture,
                Texture = gpuTexture,
                TexturePatches = patches,
                Rect = default,
                Transform = baseTransform,
                TextureSamplingMode = TextureSamplingMode.Linear
            });
        }

        private void DrawBeam(SceneDrawingContext context, DrawBeamCommand command)
        {
            var progress = command.Progress;
            var widthFactor = MathUtils.SmoothStep(-1f, 0f, progress) * (1f - MathUtils.SmoothStep(1f, 2f, progress));
            var actualWidth = widthFactor * command.Width;
            if (!float.IsFinite(actualWidth) || !(actualWidth > 0f))
                return;

            var gpuTexture = ResolveTexture(command.Texture);
            var height = viewRelativeRect.Height;
            var rect = new SceneRect(command.X - actualWidth / 2f, -height, actualWidth, 3f * height);
            var pivot = new Vector2(command.X, height / 2f - command.JudgeOffset / 2f);
            var beamTransform =
                Matrix4x4.CreateTranslation(-pivot.X, -pivot.Y, 0f) *
                Matrix4x4.CreateRotationZ(-command.Rotate) *
                Matrix4x4.CreateTranslation(pivot.X, pivot.Y, 0f) *
                Matrix4x4.CreateScale(renderScaleX, renderScaleY, 1f);
            var sourceRect = new SceneRect(0f, 0f, gpuTexture.Width, gpuTexture.Height);
            var patchColor = IsOpaqueWhite(command.Color) ? (Vector4?)null : command.Color;
            var repeatY = command.Texture is ProGPUImage beamImg && beamImg.TextureWrapT == TextureWrapMode.Repeat && gpuTexture.Height > 0 && height > 0f;
            if (repeatY)
            {
                var tileHeight = Math.Max(1f, gpuTexture.Height * (actualWidth / Math.Max(1f, gpuTexture.Width)));
                var tileCount = Math.Clamp((int)MathF.Ceiling(rect.Height / tileHeight), 1, 64);
                var patches = RentPatchArray(tileCount);
                var topY = rect.Y;
                var endY = rect.Y + rect.Height;
                var written = 0;
                for (var t = 0; t < tileCount && topY < endY; t++)
                {
                    var segH = Math.Min(tileHeight, endY - topY);
                    var srcH = sourceRect.Height * (segH / tileHeight);
                    patches[written++] = new TexturePatch(
                        new SceneRect(0f, 0f, sourceRect.Width, srcH),
                        new SceneRect(rect.X, topY, rect.Width, segH),
                        Matrix3x2.Identity,
                        color: patchColor,
                        colorBlendMode: VertexColorBlendMode.Modulate);
                    topY += segH;
                }

                if (written < tileCount)
                {
                    var trimmed = RentPatchArray(written);
                    patches.AsSpan(0, written).CopyTo(trimmed);
                    patches = trimmed;
                }

                context.Commands.Add(new RenderCommand
                {
                    Type = RenderCommandType.DrawTexture,
                    Texture = gpuTexture,
                    TexturePatches = patches,
                    Rect = default,
                    Transform = beamTransform,
                    TextureSamplingMode = TextureSamplingMode.Linear
                });
            }
            else if (patchColor is null)
            {
                context.Commands.Add(new RenderCommand
                {
                    Type = RenderCommandType.DrawTexture,
                    Texture = gpuTexture,
                    SrcRect = sourceRect,
                    Rect = rect,
                    Transform = beamTransform,
                    TextureSamplingMode = TextureSamplingMode.Linear
                });
            }
            else
            {
                var patches = RentPatchArray(1);
                patches[0] = new TexturePatch(
                    sourceRect,
                    rect,
                    Matrix3x2.Identity,
                    color: patchColor,
                    colorBlendMode: VertexColorBlendMode.Modulate);
                context.Commands.Add(new RenderCommand
                {
                    Type = RenderCommandType.DrawTexture,
                    Texture = gpuTexture,
                    TexturePatches = patches,
                    Rect = default,
                    Transform = beamTransform,
                    TextureSamplingMode = TextureSamplingMode.Linear
                });
            }
            performanceMonitor.CountDrawCall();
        }

        private static float MaxAxisScale(Matrix4x4 transform)
        {
            var x = Vector2.TransformNormal(Vector2.UnitX, transform).Length();
            var y = Vector2.TransformNormal(Vector2.UnitY, transform).Length();
            return Math.Max(x, y);
        }

        private static bool IsOpaqueWhite(Vector4 color)
        {
            return color.X == 1f && color.Y == 1f && color.Z == 1f && color.W == 1f;
        }

        private static bool IsDashed(VertexDash dash)
        {
            return dash.DashSize > 0 && dash.GapSize > 0;
        }

        private static VertexDash NormalizeDash(VertexDash dash)
        {
            return IsDashed(dash) ? dash : VertexDash.Solider;
        }
    }
}
