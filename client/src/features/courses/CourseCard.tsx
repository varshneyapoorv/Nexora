import { BookOpen } from "lucide-react";
import { Link } from "react-router-dom";

import { Badge } from "@/components/ui/badge";
import { Card, CardContent } from "@/components/ui/card";
import { formatPrice } from "@/lib/utils";

import type { CourseCard as CourseCardData } from "./types";

const levelLabels: Record<CourseCardData["level"], string> = {
  Beginner: "Beginner",
  Intermediate: "Intermediate",
  Advanced: "Advanced",
  AllLevels: "All levels",
};

export function CourseCard({ course }: { course: CourseCardData }) {
  return (
    <Link to={`/courses/${course.slug}`} aria-label={course.title}>
      <Card className="h-full overflow-hidden transition-shadow hover:shadow-md">
        <div className="flex aspect-video items-center justify-center bg-accent">
          {course.thumbnailUrl ? (
            <img
              src={course.thumbnailUrl}
              alt=""
              loading="lazy"
              className="h-full w-full object-cover"
            />
          ) : (
            <BookOpen className="size-10 text-accent-foreground/40" aria-hidden />
          )}
        </div>
        <CardContent className="flex flex-col gap-1.5 p-4">
          <h3 className="line-clamp-2 font-semibold leading-snug">{course.title}</h3>
          {course.subtitle && (
            <p className="line-clamp-2 text-sm text-muted-foreground">{course.subtitle}</p>
          )}
          <p className="text-xs text-muted-foreground">{course.educatorDisplayName}</p>
          <div className="mt-1 flex items-center justify-between gap-2">
            <span className="font-semibold">
              {course.price === 0 ? "Free" : formatPrice(course.price, course.currency)}
            </span>
            <div className="flex items-center gap-1.5">
              <Badge variant="secondary">{levelLabels[course.level]}</Badge>
              <span className="text-xs text-muted-foreground">
                {course.lessonCount} lessons
              </span>
            </div>
          </div>
        </CardContent>
      </Card>
    </Link>
  );
}

export function CourseCardSkeletonGrid({ count = 4 }: { count?: number }) {
  return (
    <>
      {Array.from({ length: count }, (_, i) => (
        <Card key={i} className="overflow-hidden">
          <div className="aspect-video animate-pulse bg-muted" />
          <CardContent className="flex flex-col gap-2 p-4">
            <div className="h-4 w-3/4 animate-pulse rounded bg-muted" />
            <div className="h-3 w-1/2 animate-pulse rounded bg-muted" />
            <div className="h-4 w-1/4 animate-pulse rounded bg-muted" />
          </CardContent>
        </Card>
      ))}
    </>
  );
}
