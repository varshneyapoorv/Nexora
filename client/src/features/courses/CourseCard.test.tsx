import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it } from "vitest";

import { CourseCard } from "./CourseCard";
import type { CourseCard as CourseCardData } from "./types";

const course: CourseCardData = {
  id: "c1",
  slug: "react-19-for-beginners-abc123",
  title: "React 19 for Beginners",
  subtitle: "Hooks, actions and the compiler",
  thumbnailUrl: null,
  educatorDisplayName: "Nexora Academy",
  price: 499,
  currency: "INR",
  level: "Beginner",
  isFeatured: true,
  lessonCount: 6,
};

describe("CourseCard", () => {
  it("renders title, educator, level, lesson count and INR price, linking to the course page", () => {
    render(
      <MemoryRouter>
        <CourseCard course={course} />
      </MemoryRouter>,
    );

    expect(screen.getByText("React 19 for Beginners")).toBeInTheDocument();
    expect(screen.getByText("Nexora Academy")).toBeInTheDocument();
    expect(screen.getByText("Beginner")).toBeInTheDocument();
    expect(screen.getByText("6 lessons")).toBeInTheDocument();
    expect(screen.getByText("₹499")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "React 19 for Beginners" })).toHaveAttribute(
      "href",
      "/courses/react-19-for-beginners-abc123",
    );
  });

  it("shows Free instead of ₹0 for free courses", () => {
    render(
      <MemoryRouter>
        <CourseCard course={{ ...course, price: 0 }} />
      </MemoryRouter>,
    );
    expect(screen.getByText("Free")).toBeInTheDocument();
  });
});
