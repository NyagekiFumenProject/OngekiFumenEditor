using OngekiFumenEditor.Modules.FumenVisualEditor.Graphics.Drawing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace OngekiFumenEditor.Kernel.Graphics
{
    public class CommonDrawingBase : IDrawing
    {
        private Stack<Matrix4x4> modelMatrices = new Stack<Matrix4x4>([Matrix4x4.Identity]);
        private Stack<Matrix4x4> viewMatrices = new Stack<Matrix4x4>();
        private Stack<Matrix4x4> projectionMatrices = new Stack<Matrix4x4>();

        #region Model Matrix

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PushOverrideModelMatrix(Matrix4x4 modelMatrix)
        {
            modelMatrices.Push(modelMatrix);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool PopOverrideModelMatrix(out Matrix4x4 modelMatrix)
        {
            modelMatrix = Matrix4x4.Identity;
            // Keep the initial Identity sentinel so GetOverrideModelMatrix().Peek() never throws.
            if (modelMatrices.Count <= 1)
                return false;

            modelMatrix = modelMatrices.Pop();
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Matrix4x4 GetOverrideModelMatrix()
        {
            return modelMatrices.Peek();
        }

        #endregion

        #region View Matrix

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PushOverrideViewMatrix(Matrix4x4 viewMatrix)
        {
            viewMatrices.Push(viewMatrix);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool PopOverrideViewMatrix(out Matrix4x4 viewMatrix)
        {
            viewMatrix = Matrix4x4.Identity;
            if (viewMatrices.Count == 0)
                return false;

            viewMatrix = viewMatrices.Pop();
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Matrix4x4 GetOverrideViewMatrixOrDefault(DrawingTargetContext ctx)
        {
            return viewMatrices.Count == 0 ? ctx.ViewMatrix : viewMatrices.Peek();
        }

        #endregion

        #region Projection Matrix

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PushOverrideProjectionMatrix(Matrix4x4 projectionMatrix)
        {
            projectionMatrices.Push(projectionMatrix);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool PopOverrideProjectionMatrix(out Matrix4x4 projectionMatrix)
        {
            projectionMatrix = Matrix4x4.Identity;
            if (projectionMatrices.Count == 0)
                return false;

            projectionMatrix = projectionMatrices.Pop();
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Matrix4x4 GetOverrideProjectionMatrixOrDefault(DrawingTargetContext ctx)
        {
            return projectionMatrices.Count == 0 ? ctx.ProjectionMatrix : projectionMatrices.Peek();
        }

        #endregion

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Matrix4x4 GetOverrideViewProjectMatrixOrDefault(DrawingTargetContext ctx)
        {
            var v = GetOverrideViewMatrixOrDefault(ctx);
            var p = GetOverrideProjectionMatrixOrDefault(ctx);
            var vp = v * p;

            // Offscreen rendering (ctx.FlipY) negates NDC y: the GL texture row order is the opposite of the Bitmap/Skia image row order, so compensate once on the drawing side.
            if (ctx is { FlipY: true })
                vp *= Matrix4x4.CreateScale(1, -1, 1);

            return vp;
        }
    }
}
