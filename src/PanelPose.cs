using Rhino.Geometry;

namespace SOStyleRhino;

internal enum PanelOrientation { Portrait, Landscape, FaceUp, FaceUp90 }

internal static class PanelPose
{
    internal const string FaceUp90Key = "SO-STYLE.FaceUp90";

    internal static PanelOrientation Of(Transform placement, bool faceUp90)
    {
        var (right, up) = Axes(placement);
        var normal = Vector3d.CrossProduct(right, up);
        if (normal.Z > 0.999999)
            return faceUp90 ? PanelOrientation.FaceUp90 : PanelOrientation.FaceUp;
        return Math.Abs(up.Z) < Math.Sqrt(0.5) ? PanelOrientation.Landscape : PanelOrientation.Portrait;
    }

    internal static Transform Reorient(Transform placement, PanelOrientation orientation, bool wasFaceUp90)
    {
        var (right, up) = Axes(placement);
        var normal = Vector3d.CrossProduct(right, up);
        var pivot = new Point3d(placement.M03, placement.M13, placement.M23);
        var baseline = wasFaceUp90 && normal.Z > 0.999999 ? Vector3d.CrossProduct(right, Vector3d.ZAxis) : right;
        return Transform.PlaneToPlane(new Plane(pivot, right, up), Mount(pivot, normal, baseline, orientation));
    }

    internal static Transform Place(Point3d point, Vector3d right, PanelOrientation orientation)
    {
        right.Z = 0;
        if (!right.Unitize())
            right = Vector3d.XAxis;
        var normal = Vector3d.CrossProduct(right, Vector3d.ZAxis);
        return Transform.PlaneToPlane(new Plane(Point3d.Origin, Vector3d.XAxis, Vector3d.ZAxis),
            Mount(point, normal, right, orientation));
    }

    private static Plane Mount(Point3d point, Vector3d normal, Vector3d right, PanelOrientation orientation)
    {
        var horizontalRight = Vector3d.CrossProduct(Vector3d.ZAxis, normal);
        if (Math.Abs(normal.Z) > 0.999999)
        {
            horizontalRight = new Vector3d(right.X, right.Y, 0);
            if (!horizontalRight.Unitize())
                horizontalRight = Vector3d.XAxis;
            normal = Vector3d.CrossProduct(horizontalRight, Vector3d.ZAxis);
        }
        else
            horizontalRight.Unitize();

        var planUp = Vector3d.CrossProduct(Vector3d.ZAxis, horizontalRight);
        if (orientation is PanelOrientation.FaceUp or PanelOrientation.FaceUp90)
            return orientation == PanelOrientation.FaceUp90
                ? new Plane(point, planUp, -horizontalRight) : new Plane(point, horizontalRight, planUp);

        var wallUp = Vector3d.CrossProduct(normal, horizontalRight);
        return orientation == PanelOrientation.Landscape
            ? new Plane(point, wallUp, -horizontalRight)
            : new Plane(point, horizontalRight, wallUp);
    }

    private static (Vector3d Right, Vector3d Up) Axes(Transform transform)
    {
        var right = new Vector3d(transform.M00, transform.M10, transform.M20);
        var up = new Vector3d(transform.M02, transform.M12, transform.M22);
        var valid = right.Unitize();
        up -= (up * right) * right;
        if (!valid || !up.Unitize())
            throw new InvalidOperationException(Ui.Text("面板的放置平面無效", "Invalid mounting plane",
                "取り付け平面が無効です", "설치 평면이 유효하지 않습니다"));
        return (right, up);
    }
}
