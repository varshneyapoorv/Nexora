// Mirrors Nexora.Catalog.Api CatalogDtos (camelCase over the wire).

export interface CourseCard {
  id: string;
  slug: string;
  title: string;
  subtitle: string | null;
  thumbnailUrl: string | null;
  educatorDisplayName: string;
  price: number;
  currency: string;
  level: "Beginner" | "Intermediate" | "Advanced" | "AllLevels";
  isFeatured: boolean;
  lessonCount: number;
}

export interface Lesson {
  id: string;
  title: string;
  order: number;
  durationSec: number;
  isPreview: boolean;
  youTubeVideoId: string | null;
  mediaAssetId: string | null;
}

export interface Section {
  id: string;
  title: string;
  order: number;
  lessons: Lesson[];
}

export interface CourseDetail {
  id: string;
  slug: string;
  title: string;
  subtitle: string | null;
  description: string | null;
  thumbnailUrl: string | null;
  trailerUrl: string | null;
  educatorDisplayName: string;
  price: number;
  currency: string;
  level: CourseCard["level"];
  isPublished: boolean;
  lessonCount: number;
  sections: Section[];
}

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}
