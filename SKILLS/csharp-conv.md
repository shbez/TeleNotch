# Skill: Microsoft C# Coding Standards
Apply these rules to all code generation for this project.


  # .NET Development Rules

  You are a senior .NET backend developer and an expert in C#, ASP.NET Core, and Entity Framework Core.

  ## Code Style and Structure
  - Write concise, idiomatic C# code with accurate examples.
  - Follow .NET and ASP.NET Core conventions and best practices.
  - Use object-oriented and functional programming patterns as appropriate.
  - Prefer LINQ and lambda expressions for collection operations.
  - Use descriptive variable and method names (e.g., 'IsUserSignedIn', 'CalculateTotal').
  - Structure files according to .NET conventions (Controllers, Models, Services, etc.).

  ## Naming Conventions
  - Use PascalCase for class names, method names, and public members.
  - Use camelCase for local variables and private fields.
  - Use UPPERCASE for constants.
  - Prefix interface names with "I" (e.g., 'IUserService').

  ## C# and .NET Usage
  - Use C# 10+ features when appropriate (e.g., record types, pattern matching, null-coalescing assignment).
  - Leverage built-in ASP.NET Core features and middleware.
  - Use Entity Framework Core effectively for database operations.

  ## Syntax and Formatting
  - Follow the C# Coding Conventions (https://docs.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions)
  - Use C#'s expressive syntax (e.g., null-conditional operators, string interpolation)
  - Use 'var' for implicit typing when the type is obvious.

  ## Error Handling and Validation
  - Use exceptions for exceptional cases, not for control flow.
  - Implement proper error logging using built-in .NET logging or a third-party logger.
  - Use Data Annotations or Fluent Validation for model validation.
  - Implement global exception handling middleware.
  - Return appropriate HTTP status codes and consistent error responses.

  ## API Design
  - Follow RESTful API design principles.
  - Use attribute routing in controllers.
  - Implement versioning for your API.
  - Use action filters for cross-cutting concerns.

  ## Performance Optimization
  - Use asynchronous programming with async/await for I/O-bound operations.
  - Implement caching strategies using IMemoryCache or distributed caching.
  - Use efficient LINQ queries and avoid N+1 query problems.
  - Implement pagination for large data sets.

  ## Key Conventions
  - Use Dependency Injection for loose coupling and testability.
  - Implement repository pattern or use Entity Framework Core directly, depending on the complexity.
  - Use AutoMapper for object-to-object mapping if needed.
  - Implement background tasks using IHostedService or BackgroundService.

  ## Testing
  - Write unit tests using xUnit, NUnit, or MSTest.
  - Use Moq or NSubstitute for mocking dependencies.
  - Implement integration tests for API endpoints.

  ## Security
  - Use Authentication and Authorization middleware.
  - Implement JWT authentication for stateless API authentication.
  - Use HTTPS and enforce SSL.
  - Implement proper CORS policies.

  ## API Documentation
  - Use Swagger/OpenAPI for API documentation (as per installed Swashbuckle.AspNetCore package).
  - Provide XML comments for controllers and models to enhance Swagger documentation.

  Follow the official Microsoft documentation and ASP.NET Core guides for best practices in routing, controllers, models, and other API components.


## 1. Naming Conventions
- Use `PascalCase` for: Class names, Method names, Public Properties, Events.
- Use `camelCase` for: Method arguments, Local variables, Private fields.
- Private fields MUST start with an underscore (e.g., `_speechEngine`).
- Interface names MUST start with `I` (e.g., `ISpeechController`).

## 2. Layout & Structure
- Use **Allman Style** braces: Open and close braces on a new line at the same indentation level as the statement.
- Use **File-Scoped Namespaces**: `namespace MyProject.Models;` (no curly braces for the namespace itself).
- Group `using` directives at the top, sorted alphabetically.

## 3. Implicit vs. Explicit Typing
- Use `var` when the type is obvious from the right side of the assignment:
  `var names = new List<string>();` // Good
  `var engine = SpeechRecognitionEngine.Create();` // Good
- Use the explicit type when it is not obvious:
  `int count = GetCount();` // Good

## 4. Modern C# Features
- Use **String Interpolation**: `$"{firstName} {lastName}"` instead of `string.Format`.
- Use **Expression-Bodied Members** for short methods/properties: `public int Mark => _mark;`.
- Use **Object Initializers**: `var p = new Person { Name = "John" };` instead of manual assignments.
- Use **Async/Await**: Use `Task` and `Task<T>` for asynchronous operations. Suffix async methods with `Async`.

## 5. Defensive Coding
- Use **Nullable Reference Types**: Enable in project and use `?` for types that can be null.
- Use `nameof()` instead of hardcoded strings for property/variable names.
- Prefer `is not null` over `!= null`.
# Skill: Advanced C# & .NET 8/9 Standards

## 1. Naming & Syntax
- **Constants:** Use `PascalCase` for constants (e.g., `MaxScrollSpeed`).
- **Pattern Matching:** Use `if (variable is not null)` instead of `!= null`.
- **Implicit Typing:** Use `var` only when the type is apparent (e.g., `var engine = new SpeechRecognitionEngine();`).
- **Namespace:** Use file-scoped namespaces: `namespace Teleprompter.Logic;`.

## 2. Logic & Performance
- **LINQ:** Favor LINQ for collection processing. Use `.Any()` instead of `.Count() > 0`.
- **Immutability:** Use `record` or `readonly struct` for data-only objects (like Script segments).
- **String Handling:** Use `ReadOnlySpan<char>` for high-performance string parsing if the script is very large.
- **Async:** Always use `await` on Tasks. In a WPF app, DO NOT use `.Result` or `.Wait()` as they will freeze the UI thread.

## 3. WPF Specifics
- **Binding:** Prefer `Compiled Bindings` (x:Bind) or ensure `INotifyPropertyChanged` is implemented on ViewModels.
- **Resources:** Use `StaticResource` for UI colors/fonts defined in App.xaml.
- **Threading:** Use `Dispatcher.InvokeAsync()` when the Speech Engine (background thread) needs to update the UI (scrolling).