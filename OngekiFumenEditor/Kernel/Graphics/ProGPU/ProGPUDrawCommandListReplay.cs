using System;
using System.Collections.Generic;
using System.Numerics;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands;
using OngekiFumenEditor.Kernel.Graphics.DrawCommands.DefaultDrawCommands;
using OngekiFumenEditor.Kernel.Graphics.Performence;
using OngekiFumenEditor.Modules.FumenVisualEditor.Graphics.Drawing;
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

        private readonly IRenderContext renderContext;
        private readonly DrawCommandListFrameState frameState;
        private readonly WgpuContext gpuContext;
        private readonly Compositor compositor;
        private readonly ProGPUStringDrawing stringDrawing;
        private readonly DrawingTargetContext targetContext;

        private readonly Stack<Matrix4x4> modelMatrixStack = new();
        private readonly Stack<Matrix4x4> viewMatrixStack = new();
        private readonly Stack<Matrix4x4> projectionMatrixStack = new();

        private readonly List<ReplayLineSegment> lineSegments = new();
        private readonly List<LineRun> lineRuns = new();
        private readonly List<Vector2> polygonPositions = new();
        private readonly List<Vector4> polygonColors = new();
        private readonly List<TexturePatch> texturePatchBuffer = new();

        private Matrix4x4 currentModelMatrix;
        private Matrix4x4 currentViewMatrix;
        private Matrix4x4 currentProjectionMatrix;

        public ProGPUDrawCommandListReplay(
            IRenderContext renderContext,
            DrawCommandListFrameState frameState,
            WgpuContext gpuContext,
            Compositor compositor,
            ProGPUStringDrawing stringDrawing)
        {
            this.renderContext = renderContext ?? throw new ArgumentNullException(nameof(renderContext));
            this.gpuContext = gpuContext ?? throw new ArgumentNullException(nameof(gpuContext));
            this.compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
            this.stringDrawing = stringDrawing ?? throw new ArgumentNullException(nameof(stringDrawing));
            this.frameState = frameState;

            currentModelMatrix = frameState.ModelMatrix;
            currentViewMatrix = frameState.ViewMatrix;
            currentProjectionMatrix = frameState.ProjectionMatrix;

            targetContext = new DrawingTargetContext
            {
                ViewRelativeRect = new VisibleRect(
                    new Vector2(frameState.ViewWidth, 0),
                    new Vector2(0, frameState.ViewHeight)),
                ViewWidth = frameState.ViewWidth,
                ViewHeight = frameState.ViewHeight,
                RenderScaleX = frameState.RenderScaleX,
                RenderScaleY = frameState.RenderScaleY,
                ViewMatrix = frameState.ViewMatrix,
                ProjectionMatrix = frameState.ProjectionMatrix
            };
        }

        private IPerfomenceMonitor PerfomenceMonitor =>
            renderContext.PerfomenceMonitor ?? DummyPerformenceMonitor.Instance;

        private Matrix4x4 BaseTransform =>
            currentModelMatrix *
            currentViewMatrix *
            Matrix4x4.CreateScale(1f, -1f, 1f) *
            Matrix4x4.CreateTranslation(targetContext.ViewWidth / 2f, targetContext.ViewHeight / 2f, 0f) *
            Matrix4x4.CreateScale(targetContext.RenderScaleX, targetContext.RenderScaleY, 1f);

        public void Present(SceneDrawingContext context, IReadOnlyList<DrawCommand> commands)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(commands);

            foreach (var command in commands)
            {
                var perfomenceMonitor = PerfomenceMonitor;
                perfomenceMonitor.OnBeginDrawCommand(command);
                try
                {
                    Present(context, command);
                }
                finally
                {
                    perfomenceMonitor.OnAfterDrawCommand(command);
                }
            }
        }

        private void Present(SceneDrawingContext context, DrawCommand command)
        {
            switch (command)
            {
                case SetCurrentModelMatrixCommand setCurrentModelMatrixCommand:
                    currentModelMatrix = setCurrentModelMatrixCommand.Matrix;
                    break;
                case SetCurrentViewMatrixCommand setCurrentViewMatrixCommand:
                    SetCurrentViewMatrix(setCurrentViewMatrixCommand.Matrix);
                    break;
                case SetCurrentProjectionMatrixCommand setCurrentProjectionMatrixCommand:
                    SetCurrentProjectionMatrix(setCurrentProjectionMatrixCommand.Matrix);
                    break;
                case SetCurrentRectCommand setCurrentRectCommand:
                    targetContext.ViewRelativeRect = setCurrentRectCommand.Rect;
                    break;
                case PushModelMatrixCommand pushModelMatrixCommand:
                    modelMatrixStack.Push(currentModelMatrix);
                    currentModelMatrix = pushModelMatrixCommand.Matrix;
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
                    currentModelMatrix = PopMatrix(modelMatrixStack, nameof(PopModelMatrixCommand));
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
                        renderContext,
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

        private void SetCurrentViewMatrix(Matrix4x4 matrix)
        {
            currentViewMatrix = matrix;
            targetContext.ViewMatrix = matrix;
        }

        private void SetCurrentProjectionMatrix(Matrix4x4 matrix)
        {
            currentProjectionMatrix = matrix;
            targetContext.ProjectionMatrix = matrix;
        }

        private static Matrix4x4 PopMatrix(Stack<Matrix4x4> stack, string commandName)
        {
            if (stack.Count == 0)
                throw new InvalidOperationException($"{commandName} called without a matching push.");

            return stack.Pop();
        }

        private void DrawLines(SceneDrawingContext context, IReadOnlyList<LineVertex> points, float lineWidth)
        {
            if (points.Count < 2 || !(lineWidth > 0f))
                return;

            BuildLineSegments(points);
            if (lineSegments.Count == 0)
                return;

            BuildLineRuns();
            var baseTransform = BaseTransform;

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

        private void BuildLineSegments(IReadOnlyList<LineVertex> points)
        {
            lineSegments.Clear();
            for (var i = 0; i < points.Count - 1; i++)
            {
                var start = points[i];
                var end = points[i + 1];
                var length = Vector2.Distance(start.Point, end.Point);
                if (!(length > 0f))
                    continue;

                lineSegments.Add(new ReplayLineSegment(
                    start.Point,
                    end.Point,
                    start.Color,
                    end.Color,
                    NormalizeDash(start.Dash),
                    length));
            }
        }

        private void BuildLineRuns()
        {
            lineRuns.Clear();
            var hasCurrent = false;

            for (var segmentIndex = 0; segmentIndex < lineSegments.Count; segmentIndex++)
            {
                var segment = lineSegments[segmentIndex];
                var isGradient = segment.IsGradient;
                var color = segment.StartColor;
                var dash = segment.Dash;

                if (hasCurrent && !isGradient && !lineRuns[^1].HasGradient &&
                    lineRuns[^1].Color == color && lineRuns[^1].Dash == dash)
                {
                    var run = lineRuns[^1];
                    var previousEnd = lineSegments[run.StartIndex + run.Count - 1].EndPoint;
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
            for (var i = run.StartIndex; i < run.StartIndex + run.Count; i++)
            {
                var segment = lineSegments[i];
                var brush = new LinearGradientBrush(
                    segment.StartPoint,
                    segment.EndPoint,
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
                PerfomenceMonitor.CountDrawCall();
            }
        }

        private void DrawSolidRun(SceneDrawingContext context, LineRun run, float lineWidth, Matrix4x4 baseTransform)
        {
            var dashed = IsDashed(run.Dash);
            var path = new PathGeometry { FillRule = FillRule.Nonzero };

            if (run.IsContinuousPolyline && !dashed)
            {
                var first = lineSegments[run.StartIndex];
                var figure = new PathFigure(first.StartPoint, isClosed: false)
                {
                    IsFilled = true
                };
                for (var i = run.StartIndex; i < run.StartIndex + run.Count; i++)
                    figure.Segments.Add(new LineSegment(lineSegments[i].EndPoint));
                path.Figures.Add(figure);
            }
            else
            {
                PathFigure currentFigure = null;
                var previousEnd = new Vector2(float.NaN, float.NaN);
                for (var i = run.StartIndex; i < run.StartIndex + run.Count; i++)
                {
                    var segment = lineSegments[i];
                    if (dashed || currentFigure is null || segment.StartPoint != previousEnd)
                    {
                        currentFigure = new PathFigure(segment.StartPoint, isClosed: false)
                        {
                            IsFilled = true
                        };
                        path.Figures.Add(currentFigure);
                    }

                    currentFigure.Segments.Add(new LineSegment(segment.EndPoint));
                    previousEnd = segment.EndPoint;
                }
            }

            var pen = new Pen(new SolidColorBrush(run.Color), lineWidth, PenLineJoin.Miter)
            {
                StartLineCap = PenLineCap.Flat,
                EndLineCap = PenLineCap.Flat,
                DashCap = PenLineCap.Flat
            };
            ApplyDash(pen, run.Dash, lineWidth);

            context.DrawPath(null, pen, path, baseTransform);
            PerfomenceMonitor.CountDrawCall();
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
            foreach (var instance in command.Instances)
            {
                if (instance.IsSolid)
                {
                    context.DrawEllipse(
                        new SolidColorBrush(instance.Color),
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
                        new Pen(new SolidColorBrush(instance.Color), thickness),
                        instance.Point,
                        instance.Radius,
                        instance.Radius,
                        baseTransform);
                }

                PerfomenceMonitor.CountDrawCall();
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

            polygonPositions.Clear();
            polygonColors.Clear();
            foreach (var vertex in command.Vertices)
            {
                polygonPositions.Add(vertex.Point);
                polygonColors.Add(vertex.Color);
            }

            var mesh = new VertexMesh2D(
                topology,
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(polygonPositions),
                colors: System.Runtime.InteropServices.CollectionsMarshal.AsSpan(polygonColors));
            context.DrawVertexMesh(
                new SolidColorBrush(Vector4.One),
                mesh,
                VertexColorBlendMode.Modulate,
                BaseTransform);
            PerfomenceMonitor.CountDrawCall();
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
                var sigma = 5f * MaxAxisScale(baseTransform);
                gpuTexture = image.GetOrCreateHighlightTexture(gpuContext, compositor, sigma);
            }
            else
            {
                gpuTexture = image.GetOrCreateTexture(gpuContext);
            }

            texturePatchBuffer.Clear();
            var sourceRect = new SceneRect(0f, 0f, gpuTexture.Width, gpuTexture.Height);
            foreach (var instance in instances)
            {
                var size = instance.Size;
                if (size.X == 0f || size.Y == 0f)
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
                PerfomenceMonitor.CountDrawCall();
            }

            if (texturePatchBuffer.Count == 0)
                return;

            context.Commands.Add(new RenderCommand
            {
                Type = RenderCommandType.DrawTexture,
                Texture = gpuTexture,
                TexturePatches = texturePatchBuffer.ToArray(),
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
            if (actualWidth <= 0f)
                return;

            var gpuTexture = ResolveTexture(command.Texture);
            var height = targetContext.ViewRelativeRect.Height;
            var rect = new SceneRect(command.X - actualWidth / 2f, -height, actualWidth, 3f * height);
            var pivot = new Vector2(command.X, height / 2f - command.JudgeOffset / 2f);
            var beamTransform =
                Matrix4x4.CreateTranslation(-pivot.X, -pivot.Y, 0f) *
                Matrix4x4.CreateRotationZ(-command.Rotate) *
                Matrix4x4.CreateTranslation(pivot.X, pivot.Y, 0f);
            var sourceRect = new SceneRect(0f, 0f, gpuTexture.Width, gpuTexture.Height);
            var patchColor = IsOpaqueWhite(command.Color) ? (Vector4?)null : command.Color;
            var patch = new TexturePatch(
                sourceRect,
                rect,
                Matrix3x2.Identity,
                color: patchColor,
                colorBlendMode: VertexColorBlendMode.Modulate);

            context.Commands.Add(new RenderCommand
            {
                Type = RenderCommandType.DrawTexture,
                Texture = gpuTexture,
                TexturePatches = new[] { patch },
                Rect = default,
                Transform = beamTransform,
                TextureSamplingMode = TextureSamplingMode.Linear
            });
            PerfomenceMonitor.CountDrawCall();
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
