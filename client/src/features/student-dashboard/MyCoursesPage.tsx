import { useQuery } from "@tanstack/react-query";
import { BookOpen } from "lucide-react";
import { Link, Navigate } from "react-router-dom";

import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { useAuth } from "@/features/auth/auth-context";
import { api } from "@/lib/api";

interface EnrollmentItem {
  courseId: string;
  courseTitle: string;
  enrolledAt: string;
}

/** /my-courses — the student's library, straight from Learning's enrollments. */
export function MyCoursesPage() {
  const { user, status } = useAuth();

  const enrollments = useQuery({
    queryKey: ["enrollments", "mine"],
    queryFn: () => api<EnrollmentItem[]>("/api/learning/enrollments/me"),
    enabled: status === "authenticated",
  });

  if (status === "anonymous") return <Navigate to="/login" state={{ from: "/my-courses" }} replace />;
  if (status === "restoring" || enrollments.isPending) {
    return (
      <div className="mx-auto grid w-full max-w-6xl gap-5 px-4 py-10 sm:grid-cols-2 lg:grid-cols-3">
        {Array.from({ length: 3 }, (_, i) => <Skeleton key={i} className="h-36 w-full" />)}
      </div>
    );
  }

  return (
    <div className="mx-auto w-full max-w-6xl px-4 py-10">
      <h1 className="mb-6 text-3xl font-bold tracking-tight">My courses</h1>
      {enrollments.isError ? (
        <p className="text-sm text-muted-foreground">Couldn't load your courses. Try again shortly.</p>
      ) : enrollments.data.length === 0 ? (
        <div className="flex flex-col items-start gap-3">
          <p className="text-muted-foreground">
            Nothing here yet, {user?.displayName.split(" ")[0]} — your enrolled courses will appear here.
          </p>
          <Button asChild><Link to="/courses">Browse courses</Link></Button>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {enrollments.data.map((e) => (
            <Link key={e.courseId} to={`/learn/${e.courseId}`} aria-label={e.courseTitle}>
              <Card className="h-full transition-shadow hover:shadow-md">
                <CardContent className="flex h-full flex-col gap-2 p-5">
                  <BookOpen className="size-6 text-primary" aria-hidden />
                  <h2 className="font-semibold leading-snug">{e.courseTitle}</h2>
                  <p className="mt-auto text-xs text-muted-foreground">
                    Enrolled {new Date(e.enrolledAt).toLocaleDateString()}
                  </p>
                </CardContent>
              </Card>
            </Link>
          ))}
        </div>
      )}
    </div>
  );
}
