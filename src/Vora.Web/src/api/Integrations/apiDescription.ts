export type JsonValue = string | number | boolean | null | JsonValue[] | { [key: string]: JsonValue };

export interface ApiSchema {
    $ref?: string;
    type?: string;
    format?: string;
    description?: string;
    nullable?: boolean;
    enum?: JsonValue[];
    items?: ApiSchema;
    properties?: Record<string, ApiSchema>;
    allOf?: ApiSchema[];
    oneOf?: ApiSchema[];
}

export interface ApiContent {
    schema?: ApiSchema;
    example?: JsonValue;
}

export interface ApiParameter {
    name: string;
    in: string;
    required?: boolean;
    description?: string;
    schema?: ApiSchema;
    example?: JsonValue;
}

export interface ApiOperation {
    operationId?: string;
    tags?: string[];
    summary?: string;
    description?: string;
    parameters?: ApiParameter[];
    requestBody?: { required?: boolean; content?: Record<string, ApiContent> };
    responses?: Record<string, { description?: string; content?: Record<string, ApiContent> }>;
    'x-vora-scope'?: string;
}

/** The parts of the server's OpenAPI document the admin reads. */
export interface ApiDescription {
    paths: Record<string, Record<string, ApiOperation>>;
    components?: { schemas?: Record<string, ApiSchema> };
}
